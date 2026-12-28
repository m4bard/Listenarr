/*
 * Listenarr - Audiobook Management System
 * Copyright (C) 2024-2026 Listenarr Contributors
 *
 * This program is free software: you can redistribute it and/or modify
 * it under the terms of the GNU Affero General Public License as published
 * by the Free Software Foundation, either version 3 of the License, or
 * (at your option) any later version.
 *
 * This program is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the
 * GNU Affero General Public License for more details.
 *
 * You should have received a copy of the GNU Affero General Public License
 * along with this program. If not, see <https://www.gnu.org/licenses/>.
 */
using System.Net;
using System.Text;
using System.Text.Json;
using Listenarr.Tests.Builders;
using Listenarr.Tests.Common;
using Listenarr.Tests.Mocks.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MetadataRefreshResult = Listenarr.Application.Metadata.Refresh.MetadataRefreshResult;

namespace Listenarr.Tests.Features.Api
{
    [Trait("Name", "LibraryController_MetadataRescanTests")]
    [Trait("Category", "LibraryController")]
    public class LibraryController_MetadataRescanTests : BaseTests, IClassFixture<ListenarrWebApplicationFactory>
    {
        private readonly ListenarrWebApplicationFactory _factory;

        public LibraryController_MetadataRescanTests(ListenarrWebApplicationFactory factory)
        {
            _factory = factory;
        }

        [Fact]
        public async Task RescanMetadata_UnresolvedMoveExecution_BlocksMetadataCommit()
        {
            // Given an audiobook whose failed move must be recovered before metadata commit
            var factory = _factory;
            await EnsureAudibleMetadataSourceAsync(factory);
            int audiobookId;
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ListenArrDbContext>();
                var source = Path.Join(Path.GetTempPath(), $"metadata-move-source-{Guid.NewGuid():N}");
                var target = Path.Join(Path.GetTempPath(), $"metadata-move-target-{Guid.NewGuid():N}");
                var audiobook = new AudiobookBuilder()
                    .WithTitle("Catalog Title")
                    .WithBasePath(source)
                    .WithAsin("B0MOVEFENC")
                    .WithExternalIdentifier(AudiobookExternalIdentifierType.Asin, "B0MOVEFENC", "us", isPrimary: true, source: AudiobookExternalIdentifierSource.Manual, valueNormalized: "B0MOVEFENC")
                    .Build();
                db.Audiobooks.Add(audiobook);
                await db.SaveChangesAsync();
                audiobookId = audiobook.Id;
                db.MoveJobs.Add(new MoveJob
                {
                    AudiobookId = audiobookId,
                    SourcePath = source,
                    RequestedPath = target,
                    Status = MoveJobStatus.Failed,
                    Phase = MoveJobPhase.Published,
                    FailureKind = MoveFailureKind.Unknown,
                    Entries =
                    [
                        new MoveJobEntry
                        {
                            RelativePath = "book.m4b",
                            EntryType = MoveJobEntryType.File,
                            Length = 1,
                            LastWriteTimeUtc = DateTime.UnixEpoch,
                            Sha256 = new string('A', 64),
                            CopyState = MoveJobEntryCopyState.Verified,
                            CleanupState = MoveJobEntryCleanupState.Deleted
                        }
                    ]
                });
                await db.SaveChangesAsync();
            }

            // When the audiobook is rescanned
            using var client = factory.CreateClient();
            var response = await PostRescanAsync(client, audiobookId);

            // Then the move recovery conflict blocks the metadata commit
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            var payload = await response.Content.ReadAsStringAsync();
            Assert.Contains("move_recovery_required", payload, StringComparison.Ordinal);
            using var verificationScope = factory.Services.CreateScope();
            var verification = verificationScope.ServiceProvider.GetRequiredService<ListenArrDbContext>();
            Assert.Equal(
                "Catalog Title",
                (await verification.Audiobooks.SingleAsync(book => book.Id == audiobookId)).Title);
        }

        [Fact]
        public async Task RescanMetadata_StoresContributorNamesWithoutTheirRoleSuffix()
        {
            // Given contributor fixtures with role suffixes
            var factory = _factory;
            await EnsureAudibleMetadataSourceAsync(factory);
            int audiobookId;
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ListenArrDbContext>();
                var audiobook = new AudiobookBuilder()
                    .WithTitle("The Brothers Karamazov [Naxos AudioBooks Edition]")
                    .WithAuthor("Fyodor Dostoevsky")
                    .WithAuthor("Constance Garnett - translator")
                    .WithAsin("B00EZAXAF8")
                    .WithExternalIdentifier(AudiobookExternalIdentifierType.Asin, "B00EZAXAF8", "us", isPrimary: true, source: AudiobookExternalIdentifierSource.Manual, valueNormalized: "B00EZAXAF8")
                    .Build();
                db.Audiobooks.Add(audiobook);
                await db.SaveChangesAsync();
                audiobookId = audiobook.Id;
            }

            // When the audiobook is rescanned
            using var client = factory.CreateClient();
            var response = await PostRescanAsync(client, audiobookId);

            // Then contributor names lose their role suffix
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
            using var verificationScope = factory.Services.CreateScope();
            var verification = verificationScope.ServiceProvider.GetRequiredService<ListenArrDbContext>();
            var updated = await verification.Audiobooks.SingleAsync(book => book.Id == audiobookId);
            Assert.Equal(new[] { "Fyodor Dostoevsky", "Constance Garnett" }, updated.Authors);
        }

        [Fact]
        public async Task RescanMetadata_UsesIdentifiersAndUpdatesAudiobook()
        {
            // Given an audiobook with stale metadata and fixture-backed provider metadata
            var factory = _factory;
            await EnsureAudibleMetadataSourceAsync(factory);
            int audiobookId;
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ListenArrDbContext>();
                var audiobook = new AudiobookBuilder()
                    .WithTitle("Broken Title")
                    .WithAuthor("Wrong Author")
                    .WithMonitored()
                    .WithAsin("B0TESTASIN")
                    .WithExternalIdentifier(AudiobookExternalIdentifierType.Asin, "B0TESTASIN", "us", isPrimary: true, source: AudiobookExternalIdentifierSource.Manual, valueNormalized: "B0TESTASIN")
                    .Build();

                db.Audiobooks.Add(audiobook);
                await db.SaveChangesAsync();
                audiobookId = audiobook.Id;
            }

            // When the audiobook is rescanned
            var client = factory.CreateClient();
            var response = await PostRescanAsync(client, audiobookId);
            // Then the fixture metadata replaces the stale fields
            var responseBody = await response.Content.ReadAsStringAsync();
            Assert.True(
                response.IsSuccessStatusCode,
                $"Expected success but got {(int)response.StatusCode} {response.StatusCode}: {responseBody}");

            await using (var stream = new System.IO.MemoryStream(System.Text.Encoding.UTF8.GetBytes(responseBody)))
            using (var json = await JsonDocument.ParseAsync(stream))
            {
                Assert.Equal("Metadata rescanned successfully", json.RootElement.GetProperty("message").GetString());
                Assert.Equal("Audible", json.RootElement.GetProperty("source").GetString());
                Assert.Equal("B0TESTASIN", json.RootElement.GetProperty("asin").GetString());
            }

            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ListenArrDbContext>();
                var updated = await db.Audiobooks
                    .Include(a => a.ExternalIdentifiers)
                    .FirstAsync(a => a.Id == audiobookId);

                Assert.Equal("Fixed Metadata Title", updated.Title);
                Assert.Equal("Recovered Subtitle", updated.Subtitle);
                Assert.Contains("Correct Author", updated.Authors ?? new List<string>());
                Assert.Contains("Correct Narrator", updated.Narrators ?? new List<string>());
                Assert.Equal("Test Publisher", updated.Publisher);
                Assert.Equal("<p>Recovered description</p>", updated.Description);
                Assert.True(!string.IsNullOrWhiteSpace(updated.PublishedDate));
                Assert.StartsWith("2024-01-", updated.PublishedDate);
                Assert.Equal("2024", updated.PublishYear);
                Assert.Equal(615, updated.Runtime);
                Assert.Contains("Fantasy", updated.Genres ?? new List<string>());
                Assert.Contains("Epic Fantasy", updated.Genres ?? new List<string>());
                Assert.Contains("9781234567897", updated.Isbn ?? new List<string>());
                Assert.Contains(updated.ExternalIdentifiers ?? new List<AudiobookExternalIdentifier>(), i =>
                    i.Type == AudiobookExternalIdentifierType.Isbn &&
                    i.ValueNormalized == "9781234567897");
            }

            var detailResponse = await client.GetAsync($"/api/v1/library/{audiobookId}");
            detailResponse.EnsureSuccessStatusCode();
            using (var detailJson = JsonDocument.Parse(await detailResponse.Content.ReadAsStringAsync()))
            {
                var genres = detailJson.RootElement.GetProperty("genres").EnumerateArray().Select(e => e.GetString()).ToList();
                Assert.Contains("Fantasy", genres);
                Assert.Contains("Epic Fantasy", genres);
            }

        }

        [Fact]
        public async Task RescanMetadata_KeepsTheRegionOfTheImportedAsinIdentifier()
        {
            // Given an imported ASIN from the French catalogue
            var factory = _factory;
            await EnsureAudibleMetadataSourceAsync(factory);
            int audiobookId;
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ListenArrDbContext>();
                var audiobook = new AudiobookBuilder()
                    .WithTitle("Dragons et serpents")
                    .WithAuthor("Robin Hobb")
                    .WithMonitored()
                    .WithAsin("B077XZC72T")
                    .WithExternalIdentifier(AudiobookExternalIdentifierType.Asin, "B077XZC72T", "fr", isPrimary: true, source: AudiobookExternalIdentifierSource.Imported, valueNormalized: "B077XZC72T")
                    .Build();

                db.Audiobooks.Add(audiobook);
                await db.SaveChangesAsync();
                audiobookId = audiobook.Id;
            }

            // When the audiobook is rescanned
            var response = await PostRescanAsync(factory.CreateClient(), audiobookId);
            // Then the French catalogue supplies metadata and keeps the ASIN region
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());

            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ListenArrDbContext>();
                var updated = await db.Audiobooks
                    .Include(a => a.ExternalIdentifiers)
                    .FirstAsync(a => a.Id == audiobookId);

                // The ISBN proves the imported identifiers were rebuilt by this rescan.
                Assert.Contains(updated.ExternalIdentifiers!, i =>
                    i.Type == AudiobookExternalIdentifierType.Isbn && i.ValueNormalized == "9782290000007");
                var asin = Assert.Single(updated.ExternalIdentifiers!, i => i.Type == AudiobookExternalIdentifierType.Asin);
                Assert.Equal("fr", asin.Region);
            }
        }

        [Fact]
        public async Task RescanMetadata_DoesNotSwitchCatalogueWhenTheAsinRegionHasNoRecord()
        {
            // Given a French ASIN with no French catalogue record
            var factory = _factory;
            await EnsureAudibleMetadataSourceAsync(factory);
            int audiobookId;
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ListenArrDbContext>();
                var audiobook = new AudiobookBuilder()
                    .WithTitle("Une princesse de Mars")
                    .WithAuthor("Edgar Rice Burroughs")
                    .WithMonitored()
                    .WithAsin("B0FRMISS01")
                    .WithExternalIdentifier(AudiobookExternalIdentifierType.Asin, "B0FRMISS01", "fr", isPrimary: true, source: AudiobookExternalIdentifierSource.Manual, valueNormalized: "B0FRMISS01")
                    .Build();

                db.Audiobooks.Add(audiobook);
                await db.SaveChangesAsync();
                audiobookId = audiobook.Id;
            }

            // When the audiobook is rescanned
            var response = await PostRescanAsync(factory.CreateClient(), audiobookId);
            // Then no other catalogue is tried and the record stays unchanged
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);

            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ListenArrDbContext>();
                var unchanged = await db.Audiobooks
                    .Include(a => a.ExternalIdentifiers)
                    .FirstAsync(a => a.Id == audiobookId);

                Assert.Equal("Une princesse de Mars", unchanged.Title);
                var asin = Assert.Single(unchanged.ExternalIdentifiers!, i => i.Type == AudiobookExternalIdentifierType.Asin);
                Assert.Equal("fr", asin.Region);
            }
        }

        [Fact]
        public async Task RescanMetadata_PublishesImageOnlyAfterMetadataCommit()
        {
            // Given fixture metadata with a cover image
            const string asin = "B0IMGORDER";
            const string sourceImage = "https://example.test/cover.jpg";
            Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program>?
                configuredFactory = null;
            var imageCache = new Mock<IImageCacheService>();
            imageCache.Setup(service => service.MoveToLibraryStorageAsync(
                    asin,
                    sourceImage,
                    It.IsAny<bool>()))
                .Returns(async () =>
                {
                    using var scope = configuredFactory!.Services.CreateScope();
                    var db = scope.ServiceProvider
                        .GetRequiredService<ListenArrDbContext>();
                    var persisted = await db.Audiobooks.AsNoTracking()
                        .SingleAsync(candidate => candidate.Asin == asin);
                    Assert.Equal("Committed Before Image", persisted.Title);
                    Assert.Equal(sourceImage, persisted.ImageUrl);
                    return "library-images/committed-cover.jpg";
                });
            configuredFactory = _factory.WithWebHostBuilder(builder =>
            {
                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<IImageCacheService>();
                    services.AddSingleton(imageCache.Object);
                });
            });
            await EnsureAudibleMetadataSourceAsync(configuredFactory);

            int audiobookId;
            using (var scope = configuredFactory.Services.CreateScope())
            {
                var db = scope.ServiceProvider
                    .GetRequiredService<ListenArrDbContext>();
                var audiobook = new AudiobookBuilder()
                    .WithTitle("Before Image Rescan")
                    .WithAsin(asin)
                    .WithExternalIdentifier(AudiobookExternalIdentifierType.Asin, asin, "us", isPrimary: true, source: AudiobookExternalIdentifierSource.Manual, valueNormalized: asin)
                    .Build();
                db.Audiobooks.Add(audiobook);
                await db.SaveChangesAsync();
                audiobookId = audiobook.Id;
            }

            // When the audiobook is rescanned
            var response = await PostRescanAsync(
                configuredFactory.CreateClient(),
                audiobookId);

            // Then the image is published only after the metadata commit
            response.EnsureSuccessStatusCode();
            using var verificationScope =
                configuredFactory.Services.CreateScope();
            var verification = verificationScope.ServiceProvider
                .GetRequiredService<ListenArrDbContext>();
            var updated = await verification.Audiobooks.AsNoTracking()
                .SingleAsync(candidate => candidate.Id == audiobookId);
            Assert.Equal(
                "/library-images/committed-cover.jpg",
                updated.ImageUrl);
            imageCache.Verify(service => service.MoveToLibraryStorageAsync(
                asin,
                sourceImage,
                It.IsAny<bool>()), Times.Once);
        }

        [Fact]
        public async Task RescanMetadata_BasePathChangesDuringProviderLookup_PreservesCurrentPath()
        {
            // Given a fixture-backed metadata lookup that pauses mid-request
            var lookupStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var releaseLookup = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var factory = _factory.WithWebHostBuilder(builder =>
            {
                builder.ConfigureServices(services => RegisterTestMetadataService(services, async call =>
                {
                    lookupStarted.SetResult();
                    await releaseLookup.Task;
                    return await call();
                }));
            });
            await EnsureAudibleMetadataSourceAsync(factory);

            var oldBasePath = Path.Join(Path.GetTempPath(), $"metadata-rescan-old-{Guid.NewGuid():N}");
            var newBasePath = Path.Join(Path.GetTempPath(), $"metadata-rescan-new-{Guid.NewGuid():N}");
            int audiobookId;
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ListenArrDbContext>();
                var audiobook = new AudiobookBuilder()
                    .WithTitle("Before Race")
                    .WithBasePath(oldBasePath)
                    .WithAsin("B0PATHRACE")
                    .WithExternalIdentifier(AudiobookExternalIdentifierType.Asin, "B0PATHRACE", "us", isPrimary: true, source: AudiobookExternalIdentifierSource.Manual, valueNormalized: "B0PATHRACE")
                    .Build();
                db.Audiobooks.Add(audiobook);
                await db.SaveChangesAsync();
                audiobookId = audiobook.Id;
            }

            // When the base path changes while the provider lookup is in flight
            var client = factory.CreateClient();
            var rescan = PostRescanAsync(client, audiobookId);
            await lookupStarted.Task;
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ListenArrDbContext>();
                var audiobook = await db.Audiobooks.SingleAsync(candidate => candidate.Id == audiobookId);
                audiobook.BasePath = newBasePath;
                await db.SaveChangesAsync();
            }

            releaseLookup.SetResult();
            var response = await rescan;
            // Then the rescan commits and keeps the current base path
            response.EnsureSuccessStatusCode();

            using var verificationScope = factory.Services.CreateScope();
            var verification = verificationScope.ServiceProvider.GetRequiredService<ListenArrDbContext>();
            var updated = await verification.Audiobooks.SingleAsync(candidate => candidate.Id == audiobookId);
            Assert.Equal(FileUtils.NormalizeStoredPath(newBasePath), updated.BasePath);
            Assert.Equal("Updated During Race", updated.Title);
        }

        [Fact]
        public async Task RescanMetadata_MetadataChangesDuringProviderLookup_ReturnsConflictWithoutOverwrite()
        {
            // Given a fixture-backed metadata lookup that pauses mid-request
            var lookupStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var releaseLookup = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var factory = _factory.WithWebHostBuilder(builder =>
            {
                builder.ConfigureServices(services => RegisterTestMetadataService(services, async call =>
                {
                    lookupStarted.SetResult();
                    await releaseLookup.Task;
                    return await call();
                }));
            });
            await EnsureAudibleMetadataSourceAsync(factory);

            int audiobookId;
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ListenArrDbContext>();
                var audiobook = new AudiobookBuilder()
                    .WithTitle("Original Title")
                    .WithAsin("B0METARACE")
                    .WithExternalIdentifier(AudiobookExternalIdentifierType.Asin, "B0METARACE", "us", isPrimary: true, source: AudiobookExternalIdentifierSource.Manual, valueNormalized: "B0METARACE")
                    .Build();
                db.Audiobooks.Add(audiobook);
                await db.SaveChangesAsync();
                audiobookId = audiobook.Id;
            }

            // When the metadata changes while the provider lookup is in flight
            var client = factory.CreateClient();
            var rescan = PostRescanAsync(client, audiobookId);
            await lookupStarted.Task;
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ListenArrDbContext>();
                var audiobook = await db.Audiobooks.SingleAsync(candidate => candidate.Id == audiobookId);
                audiobook.Title = "Manual Title";
                await db.SaveChangesAsync();
            }

            releaseLookup.SetResult();
            var response = await rescan;
            // Then the rescan returns a conflict and does not overwrite the manual change
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Contains(
                "audiobook_metadata_changed",
                await response.Content.ReadAsStringAsync(),
                StringComparison.Ordinal);

            using var verificationScope = factory.Services.CreateScope();
            var verification = verificationScope.ServiceProvider.GetRequiredService<ListenArrDbContext>();
            Assert.Equal(
                "Manual Title",
                (await verification.Audiobooks.SingleAsync(candidate => candidate.Id == audiobookId)).Title);
        }

        [Fact]
        public async Task RescanMetadata_RequestCancelledDuringProviderLookup_DoesNotCommit()
        {
            // Given a fixture-backed metadata lookup that pauses mid-request
            const string asin = "B0CANCEL01";
            var lookupStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var releaseLookup = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var factory = _factory.WithWebHostBuilder(builder =>
            {
                builder.ConfigureServices(services => RegisterTestMetadataService(services, async call =>
                {
                    lookupStarted.SetResult();
                    await releaseLookup.Task;
                    return await call();
                }));
            });
            await EnsureAudibleMetadataSourceAsync(factory);

            int audiobookId;
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ListenArrDbContext>();
                var audiobook = new AudiobookBuilder()
                    .WithTitle("Original Title")
                    .WithAsin(asin)
                    .WithExternalIdentifier(AudiobookExternalIdentifierType.Asin, asin, "us", isPrimary: true, source: AudiobookExternalIdentifierSource.Manual, valueNormalized: asin)
                    .Build();
                db.Audiobooks.Add(audiobook);
                await db.SaveChangesAsync();
                audiobookId = audiobook.Id;
            }

            using var workflowScope = factory.Services.CreateScope();
            var workflow = workflowScope.ServiceProvider.GetRequiredService<LibraryMetadataRescanWorkflow>();
            using var cancellation = new CancellationTokenSource();
            var httpContext = new DefaultHttpContext
            {
                RequestAborted = cancellation.Token
            };

            // When the request is cancelled during the provider lookup
            var rescan = workflow.RescanAsync(audiobookId, httpContext);
            await lookupStarted.Task;
            cancellation.Cancel();
            releaseLookup.SetResult();

            // Then the rescan is cancelled and no metadata is committed
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => rescan);

            using var verificationScope = factory.Services.CreateScope();
            var verification = verificationScope.ServiceProvider.GetRequiredService<ListenArrDbContext>();
            Assert.Equal(
                "Original Title",
                (await verification.Audiobooks.SingleAsync(candidate => candidate.Id == audiobookId)).Title);
        }

        [Fact]
        public async Task RescanMetadata_Returns429_WhenRepeatedImmediately_ForSameAudiobookAndActor()
        {
            // Given a fixture-backed metadata service that counts lookups
            var metadataAttempts = 0;
            var factory = _factory.WithWebHostBuilder(builder =>
            {
                builder.ConfigureServices(services => RegisterTestMetadataService(services, async call =>
                {
                    metadataAttempts++;
                    return await call();
                }));
            });
            await EnsureAudibleMetadataSourceAsync(factory);

            int audiobookId;
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ListenArrDbContext>();
                var audiobook = new AudiobookBuilder()
                    .WithTitle("Cooldown Book")
                    .WithMonitored()
                    .WithAsin("B0COOLDWN1")
                    .WithExternalIdentifier(AudiobookExternalIdentifierType.Asin, "B0COOLDWN1", "us", isPrimary: true, source: AudiobookExternalIdentifierSource.Manual, valueNormalized: "B0COOLDWN1")
                    .Build();

                db.Audiobooks.Add(audiobook);
                await db.SaveChangesAsync();
                audiobookId = audiobook.Id;
            }

            // When the same audiobook is rescanned twice in a row
            var client = factory.CreateClient();
            var first = await PostRescanAsync(client, audiobookId);
            Assert.True(first.IsSuccessStatusCode, await first.Content.ReadAsStringAsync());

            // Then the second request is rate limited without another provider lookup
            var second = await PostRescanAsync(client, audiobookId);
            Assert.Equal(HttpStatusCode.TooManyRequests, second.StatusCode);
            Assert.True(second.Headers.TryGetValues("Retry-After", out var retryAfterValues));
            Assert.True(int.TryParse(retryAfterValues!.FirstOrDefault(), out var retryAfter));
            Assert.True(retryAfter > 0);

            using (var json = JsonDocument.Parse(await second.Content.ReadAsStringAsync()))
            {
                Assert.Equal("Rescan cooldown active. Please wait " + retryAfter + " seconds before rescanning this audiobook again.", json.RootElement.GetProperty("message").GetString());
                Assert.Equal(retryAfter, json.RootElement.GetProperty("retryAfterSeconds").GetInt32());
            }

            Assert.Equal(1, metadataAttempts);
        }

        [Fact]
        public async Task RescanMetadata_CapsProviderAttempts_PerRequest()
        {
            // Given a fixture-backed metadata service that counts lookups and identifiers with no fixture
            var metadataAttempts = 0;
            var factory = _factory.WithWebHostBuilder(builder =>
            {
                builder.ConfigureServices(services => RegisterTestMetadataService(services, async call =>
                {
                    metadataAttempts++;
                    return await call();
                }));
            });
            await EnsureAudibleMetadataSourceAsync(factory);

            int audiobookId;
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ListenArrDbContext>();
                var audiobookBuilder = new AudiobookBuilder()
                    .WithTitle("Cap Test")
                    .WithMonitored();
                for (var i = 1; i <= 10; i++)
                {
                    audiobookBuilder.WithExternalIdentifier(
                        AudiobookExternalIdentifierType.Asin,
                        $"B{i:000000000}",
                        "us",
                        isPrimary: i == 1,
                        source: AudiobookExternalIdentifierSource.Manual);
                }
                var audiobook = audiobookBuilder.Build();

                db.Audiobooks.Add(audiobook);
                await db.SaveChangesAsync();
                audiobookId = audiobook.Id;
            }

            // When the audiobook with ten identifiers is rescanned
            var client = factory.CreateClient();
            var response = await PostRescanAsync(client, audiobookId);

            // Then lookups stop at eight attempts and the request reports no metadata
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            using (var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync()))
            {
                Assert.Equal("No metadata found using the available identifiers.", json.RootElement.GetProperty("message").GetString());
                Assert.False(json.RootElement.TryGetProperty("attempts", out _));
            }

            Assert.Equal(8, metadataAttempts);
        }

        private static async Task EnsureAudibleMetadataSourceAsync(Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> factory)
        {
            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ListenArrDbContext>();
            if (await db.ApiConfigurations.AnyAsync(api => api.Type == "metadata" && api.Name == "Audible"))
            {
                return;
            }

            db.ApiConfigurations.Add(new ApiConfiguration
            {
                Name = "Audible",
                BaseUrl = "https://api.audible.com",
                Type = "metadata",
                IsEnabled = true,
                Priority = 0
            });
            await db.SaveChangesAsync();
        }

        private static void RegisterTestMetadataService(
            IServiceCollection services,
            Func<Func<Task<AudiobookMetadataEnvelope?>>, Task<AudiobookMetadataEnvelope?>> aroundGetMetadata)
        {
            services.RemoveAll<IAudiobookMetadataService>();
            services.AddScoped<IAudiobookMetadataService>(sp => new TestMetadataService(
                new AudiobookMetadataService(
                    sp.GetRequiredService<ISearchService>(),
                    sp.GetRequiredService<AudibleService>(),
                    sp.GetRequiredService<IAudnexusService>(),
                    sp.GetRequiredService<ILogger<AudiobookMetadataService>>()),
                aroundGetMetadata));
        }

        [Fact]
        public async Task RescanMetadata_ProviderUnavailableInEveryRegion_Returns503()
        {
            const string asin = "B0UNREACH1";
            var metadataMock = new Mock<IAudiobookMetadataService>();
            metadataMock
                .Setup(service => service.GetMetadataAsync(asin, It.IsAny<string>(), false))
                .ThrowsAsync(new HttpRequestException("connection refused"));

            var factory = _factory.WithWebHostBuilder(builder =>
            {
                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<IAudiobookMetadataService>();
                    services.AddSingleton(metadataMock.Object);
                });
            });

            var audiobookId = await SeedBookWithAsinAsync(factory, "Unreachable Provider", asin);

            using var client = factory.CreateClient();
            var response = await PostRescanAsync(client, audiobookId);

            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal(
                "metadata_provider_unavailable",
                json.RootElement.GetProperty("code").GetString());
            Assert.Equal(
                "Metadata provider unavailable",
                json.RootElement.GetProperty("title").GetString());

            // Nothing on this path knows how long the provider wants, so nothing is invented.
            Assert.False(response.Headers.Contains("Retry-After"));
        }

        [Fact]
        public async Task RescanMetadata_FirstRegionUnavailable_AnswersFromTheNextRegion()
        {
            const string asin = "B0WIREFALL";
            var metadataMock = new Mock<IAudiobookMetadataService>();
            metadataMock
                .Setup(service => service.GetMetadataAsync(asin, "us", false))
                .ThrowsAsync(new HttpRequestException("connection refused"));
            metadataMock
                .Setup(service => service.GetMetadataAsync(asin, "uk", false))
                .ReturnsAsync(new AudiobookMetadataEnvelope(
                    new AudibleBookResponse { Asin = asin, Title = "Answered By The Second Region" },
                    "Audible",
                    "https://api.audible.com"));

            var factory = _factory.WithWebHostBuilder(builder =>
            {
                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<IAudiobookMetadataService>();
                    services.AddSingleton(metadataMock.Object);
                });
            });

            // Only an identifier with no recorded region walks more than one catalogue; one that
            // records a region stays in it (#1043).
            var audiobookId = await SeedBookWithAsinAsync(factory, "Falls Through To UK", asin, region: null);

            using var client = factory.CreateClient();
            var response = await PostRescanAsync(client, audiobookId);

            // The endpoint used to give up on the whole book once one region had failed to the
            // retry ceiling, so this was a 503 for a book the provider was perfectly willing to
            // answer about one region over.
            var body = await response.Content.ReadAsStringAsync();
            Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {body}");
            using var json = JsonDocument.Parse(body);
            Assert.Equal("uk", json.RootElement.GetProperty("region").GetString());
            Assert.Equal("Metadata rescanned successfully", json.RootElement.GetProperty("message").GetString());
        }

        [Fact]
        public async Task RescanMetadata_MissingAudiobook_Returns404Twice_WithoutSpendingTheQuota()
        {
            var factory = _factory.WithWebHostBuilder(builder => { });
            int missingId;
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ListenArrDbContext>();
                missingId = await db.Audiobooks.AnyAsync()
                    ? await db.Audiobooks.MaxAsync(book => book.Id) + 5000
                    : 5000;
            }

            using var client = factory.CreateClient();
            var first = await PostRescanAsync(client, missingId);
            var second = await PostRescanAsync(client, missingId);

            // Consuming the quota before checking the book exists armed the fifteen-second
            // cooldown on an id that was never there, so polling a deleted book locked the
            // actor out of it.
            Assert.Equal(HttpStatusCode.NotFound, first.StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, second.StatusCode);
        }

        [Fact]
        public async Task StartMetadataRefresh_EmptyBody_IsAccepted_AndTheRunIdCanBeCancelled()
        {
            var gate = new RefreshGate();
            var factory = _factory.WithWebHostBuilder(builder =>
            {
                builder.ConfigureServices(services =>
                {
                    // The coordinator, the workflow, the controller and the run registry are all
                    // the real ones; only the per-book work is stubbed, so the trigger is tested
                    // over the wire without walking whatever this class has seeded.
                    services.RemoveAll<IMetadataRefreshService>();
                    services.AddSingleton(gate);
                    services.AddScoped<IMetadataRefreshService, GatedRefreshService>();
                });
            });

            await SetMetadataRefreshEnabledAsync(factory, enabled: true);
            try
            {
                await SeedBookWithAsinAsync(factory, "Refresh Trigger Target", "B0TRIGGERX");

                using var client = factory.CreateClient();
                var csrfToken = await GetAntiforgeryTokenAsync(client);
                using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/library/refresh-metadata");
                request.Headers.Add("X-XSRF-TOKEN", csrfToken);
                var response = await client.SendAsync(request);

                // No body at all binds the request record to null, which is the whole library
                // with no force. A 400 here would mean the simplest call the UI can make does
                // not work.
                var body = await response.Content.ReadAsStringAsync();
                Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
                using var json = JsonDocument.Parse(body);
                var runId = json.RootElement.GetProperty("runId").GetGuid();
                Assert.Equal("Library", json.RootElement.GetProperty("scope").GetString());

                // Held inside its first book, so the cancel below has a run to cancel. Asserting
                // "Accepted or NotFound" could not fail for the thing the name claims: a run
                // that had already finished passed it without the cancel path being exercised.
                await gate.Entered.Task.WaitAsync(TestTimeout);

                using var cancelRequest = new HttpRequestMessage(
                    HttpMethod.Delete,
                    $"/api/v1/library/refresh-metadata/{runId}");
                cancelRequest.Headers.Add("X-XSRF-TOKEN", csrfToken);
                var cancel = await client.SendAsync(cancelRequest);

                Assert.Equal(HttpStatusCode.Accepted, cancel.StatusCode);

                // Joined before the test returns. The run is a background task over the class's
                // shared SQLite fixture, and one still walking after the method ended was a trap
                // for the next person to assert on a refresh timestamp.
                gate.Release.SetResult();
                var coordinator = (MetadataRefreshCoordinator)factory.Services
                    .GetRequiredService<IMetadataRefreshCoordinator>();
                await coordinator.WaitForIdleAsync(TestTimeout);

                var status = await client.GetAsync($"/api/v1/library/refresh-metadata/{runId}");
                using var statusJson = JsonDocument.Parse(await status.Content.ReadAsStringAsync());
                Assert.Equal("Cancelled", statusJson.RootElement.GetProperty("status").GetString());
            }
            finally
            {
                await SetMetadataRefreshEnabledAsync(factory, enabled: false);
            }
        }

        [Fact]
        public async Task StartMetadataRefresh_Returns409_WhenTheFeatureIsTurnedOff()
        {
            // The feature ships on, so this one turns it off first. A trigger that ignored the
            // setting gave an operator who had turned the feature off a button that walked the
            // whole library anyway.
            await SetMetadataRefreshEnabledAsync(_factory, false);
            using var client = _factory.CreateClient();
            var csrfToken = await GetAntiforgeryTokenAsync(client);
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/library/refresh-metadata");
            request.Headers.Add("X-XSRF-TOKEN", csrfToken);

            var response = await client.SendAsync(request);

            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Contains("metadata_refresh_disabled", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);

            await SetMetadataRefreshEnabledAsync(_factory, true);
        }

        [Fact]
        public async Task StartMetadataRefresh_UnknownField_Returns400_AndNeverCallsTheCoordinator()
        {
            // The exact mistake #299 describes: a typo'd field name silently bound to AuthorId
            // null and upgraded into a whole-library run instead of being rejected.
            var coordinator = AcceptingCoordinatorMock();
            var factory = _factory.WithWebHostBuilder(builder =>
            {
                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<IMetadataRefreshCoordinator>();
                    services.AddSingleton(coordinator.Object);
                });
            });

            using var client = factory.CreateClient();
            var response = await PostRefreshMetadataAsync(client, "{\"audiobookId\": 5}");

            var body = await response.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Contains("metadata_refresh_unknown_field", body, StringComparison.Ordinal);
            Assert.Contains("audiobookId", body, StringComparison.Ordinal);
            coordinator.Verify(
                c => c.StartAsync(It.IsAny<MetadataRefreshScopeRequest>(), It.IsAny<CancellationToken>()),
                Times.Never);
        }

        [Fact]
        public async Task StartMetadataRefresh_ADifferentUnknownField_Returns400_AndNeverCallsTheCoordinator()
        {
            // A second, differently-named typo, so the check is proven to be a real allowlist
            // rather than a single hardcoded string match.
            var coordinator = AcceptingCoordinatorMock();
            var factory = _factory.WithWebHostBuilder(builder =>
            {
                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<IMetadataRefreshCoordinator>();
                    services.AddSingleton(coordinator.Object);
                });
            });

            using var client = factory.CreateClient();
            var response = await PostRefreshMetadataAsync(client, "{\"scope\": \"author\"}");

            var body = await response.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Contains("metadata_refresh_unknown_field", body, StringComparison.Ordinal);
            Assert.Contains("scope", body, StringComparison.Ordinal);
            coordinator.Verify(
                c => c.StartAsync(It.IsAny<MetadataRefreshScopeRequest>(), It.IsAny<CancellationToken>()),
                Times.Never);
        }

        [Fact]
        public async Task StartMetadataRefresh_AuthorId_StillProducesAnAuthorScopedRequest()
        {
            var coordinator = AcceptingCoordinatorMock();
            var factory = _factory.WithWebHostBuilder(builder =>
            {
                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<IMetadataRefreshCoordinator>();
                    services.AddSingleton(coordinator.Object);
                });
            });

            using var client = factory.CreateClient();
            var response = await PostRefreshMetadataAsync(client, "{\"authorId\": 7}");

            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
            coordinator.Verify(
                c => c.StartAsync(
                    It.Is<MetadataRefreshScopeRequest>(request =>
                        request.Scope == MetadataRefreshRunScope.Author
                        && request.MonitoredAuthorId == 7
                        && !request.Force),
                    It.IsAny<CancellationToken>()),
                Times.Once);
        }

        [Fact]
        public async Task StartMetadataRefresh_ForceOnly_StillProducesALibraryScopedForcedRequest()
        {
            // The genuinely-intended whole-library case: no authorId, force set. This must keep
            // working exactly as it did before the fix.
            var coordinator = AcceptingCoordinatorMock();
            var factory = _factory.WithWebHostBuilder(builder =>
            {
                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<IMetadataRefreshCoordinator>();
                    services.AddSingleton(coordinator.Object);
                });
            });

            using var client = factory.CreateClient();
            var response = await PostRefreshMetadataAsync(client, "{\"force\": true}");

            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
            coordinator.Verify(
                c => c.StartAsync(
                    It.Is<MetadataRefreshScopeRequest>(request =>
                        request.Scope == MetadataRefreshRunScope.Library
                        && request.MonitoredAuthorId == null
                        && request.Force),
                    It.IsAny<CancellationToken>()),
                Times.Once);
        }

        [Fact]
        public async Task StartMetadataRefresh_EmptyObjectBody_StillProducesALibraryScopedRequest()
        {
            var coordinator = AcceptingCoordinatorMock();
            var factory = _factory.WithWebHostBuilder(builder =>
            {
                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<IMetadataRefreshCoordinator>();
                    services.AddSingleton(coordinator.Object);
                });
            });

            using var client = factory.CreateClient();
            var response = await PostRefreshMetadataAsync(client, "{}");

            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
            coordinator.Verify(
                c => c.StartAsync(
                    It.Is<MetadataRefreshScopeRequest>(request =>
                        request.Scope == MetadataRefreshRunScope.Library
                        && request.MonitoredAuthorId == null
                        && !request.Force),
                    It.IsAny<CancellationToken>()),
                Times.Once);
        }

        [Fact]
        public async Task StartMetadataRefresh_NullBody_StillProducesALibraryScopedRequest()
        {
            // No body at all, distinct from the Features/Api StartMetadataRefresh_EmptyBody test
            // above, which exercises the full cancel flow over the real coordinator; this one
            // asserts directly on what scope request came out of the fixed binding path.
            var coordinator = AcceptingCoordinatorMock();
            var factory = _factory.WithWebHostBuilder(builder =>
            {
                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<IMetadataRefreshCoordinator>();
                    services.AddSingleton(coordinator.Object);
                });
            });

            using var client = factory.CreateClient();
            var response = await PostRefreshMetadataAsync(client, jsonBody: null);

            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
            coordinator.Verify(
                c => c.StartAsync(
                    It.Is<MetadataRefreshScopeRequest>(request =>
                        request.Scope == MetadataRefreshRunScope.Library
                        && request.MonitoredAuthorId == null
                        && !request.Force),
                    It.IsAny<CancellationToken>()),
                Times.Once);
        }

        [Fact]
        public async Task StartMetadataRefresh_MixedCaseAuthorIdKey_StillBinds()
        {
            // Case-insensitive property matching, matching this project's existing convention
            // elsewhere (e.g. SearchRequestReader).
            var coordinator = AcceptingCoordinatorMock();
            var factory = _factory.WithWebHostBuilder(builder =>
            {
                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<IMetadataRefreshCoordinator>();
                    services.AddSingleton(coordinator.Object);
                });
            });

            using var client = factory.CreateClient();
            var response = await PostRefreshMetadataAsync(client, "{\"AuthorId\": 7}");

            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
            coordinator.Verify(
                c => c.StartAsync(
                    It.Is<MetadataRefreshScopeRequest>(request =>
                        request.Scope == MetadataRefreshRunScope.Author
                        && request.MonitoredAuthorId == 7),
                    It.IsAny<CancellationToken>()),
                Times.Once);
        }

        [Fact]
        public async Task StartMetadataRefresh_BothValidFieldsTogether_BindBoth()
        {
            var coordinator = AcceptingCoordinatorMock();
            var factory = _factory.WithWebHostBuilder(builder =>
            {
                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<IMetadataRefreshCoordinator>();
                    services.AddSingleton(coordinator.Object);
                });
            });

            using var client = factory.CreateClient();
            var response = await PostRefreshMetadataAsync(client, "{\"authorId\": 7, \"force\": true}");

            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
            coordinator.Verify(
                c => c.StartAsync(
                    It.Is<MetadataRefreshScopeRequest>(request =>
                        request.Scope == MetadataRefreshRunScope.Author
                        && request.MonitoredAuthorId == 7
                        && request.Force),
                    It.IsAny<CancellationToken>()),
                Times.Once);
        }

        [Fact]
        public async Task StartMetadataRefresh_AuthorIdWithWrongJsonType_Returns400_NotAnUnhandled500()
        {
            // A known field with the wrong JSON type (authorId sent as a quoted string) used to
            // get a clean 400 from the old strict-typed binder's automatic model validation.
            // Reading the body as JsonElement first bypasses that pipeline, so this must stay a
            // handled 400 rather than an uncaught JsonException reaching the exception handler
            // as a 500.
            var coordinator = AcceptingCoordinatorMock();
            var factory = _factory.WithWebHostBuilder(builder =>
            {
                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<IMetadataRefreshCoordinator>();
                    services.AddSingleton(coordinator.Object);
                });
            });

            using var client = factory.CreateClient();
            var response = await PostRefreshMetadataAsync(client, "{\"authorId\": \"not-a-number\"}");

            var body = await response.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Contains("metadata_refresh_invalid_body", body, StringComparison.Ordinal);
            coordinator.Verify(
                c => c.StartAsync(It.IsAny<MetadataRefreshScopeRequest>(), It.IsAny<CancellationToken>()),
                Times.Never);
        }

        private static Mock<IMetadataRefreshCoordinator> AcceptingCoordinatorMock()
        {
            var coordinator = new Mock<IMetadataRefreshCoordinator>();
            coordinator
                .Setup(c => c.StartAsync(It.IsAny<MetadataRefreshScopeRequest>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((MetadataRefreshScopeRequest request, CancellationToken _) => new MetadataRefreshStartResult(
                    true,
                    new MetadataRefreshRunSnapshot(
                        Guid.NewGuid(),
                        request.Scope.ToString(),
                        "Running",
                        0, 0, 0, 0, 0, 0, 0,
                        DateTime.UtcNow,
                        null)));
            return coordinator;
        }

        private static async Task<HttpResponseMessage> PostRefreshMetadataAsync(
            HttpClient client,
            string? jsonBody)
        {
            var csrfToken = await GetAntiforgeryTokenAsync(client);
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/library/refresh-metadata");
            request.Headers.Add("X-XSRF-TOKEN", csrfToken);
            if (jsonBody != null)
            {
                request.Content = new StringContent(jsonBody, Encoding.UTF8, "application/json");
            }

            return await client.SendAsync(request);
        }

        private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(30);

        private static async Task SetMetadataRefreshEnabledAsync(
            Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> factory,
            bool enabled)
        {
            using var scope = factory.Services.CreateScope();
            var configuration = scope.ServiceProvider.GetRequiredService<IConfigurationService>();
            var settings = await configuration.GetApplicationSettingsAsync();
            settings.MetadataRefreshEnabled = enabled;
            await configuration.SaveApplicationSettingsAsync(settings);
        }

        /// <summary>Holds the run inside its first book until the test lets it go.</summary>
        private sealed class RefreshGate
        {
            public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

            public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        /// <summary>
        /// Defers every book, so nothing stamps a refresh timestamp on the shared fixture, and
        /// waits on the gate so the run is demonstrably in flight when the test cancels it.
        /// </summary>
        private sealed class GatedRefreshService : IMetadataRefreshService
        {
            private readonly RefreshGate _gate;

            public GatedRefreshService(RefreshGate gate) => _gate = gate;

            public async Task<MetadataRefreshResult> RefreshAsync(
                int audiobookId,
                IMetadataRefreshBudget budget,
                CancellationToken cancellationToken)
            {
                _gate.Entered.TrySetResult();
                await _gate.Release.Task.WaitAsync(cancellationToken);
                return new MetadataRefreshResult(MetadataRefreshOutcome.Deferred, 0);
            }
        }

        private static async Task<int> SeedBookWithAsinAsync(
            Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> factory,
            string title,
            string asin,
            string? region = "us")
        {
            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ListenArrDbContext>();
            var audiobook = new Audiobook
            {
                Title = title,
                Asin = asin,
                // Explicitly stale, not left null. The startup backfill gives a null timestamp
                // the current time, and a book seeded moments before it runs would come out not
                // due, so a library-scoped trigger would find nothing to walk.
                LastMetadataRefreshAt = DateTime.UtcNow.AddDays(-365),
                ExternalIdentifiers =
                [
                    new AudiobookExternalIdentifier
                    {
                        Type = AudiobookExternalIdentifierType.Asin,
                        ValueRaw = asin,
                        ValueNormalized = asin,
                        Region = region,
                        IsPrimary = true,
                        Source = AudiobookExternalIdentifierSource.Manual
                    }
                ]
            };
            db.Audiobooks.Add(audiobook);
            await db.SaveChangesAsync();
            return audiobook.Id;
        }

        private static async Task<HttpResponseMessage> PostRescanAsync(HttpClient client, int audiobookId)
        {
            var csrfToken = await GetAntiforgeryTokenAsync(client);
            using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/library/{audiobookId}/rescan-metadata");
            request.Headers.Add("X-XSRF-TOKEN", csrfToken);
            return await client.SendAsync(request);
        }

        private static async Task<string> GetAntiforgeryTokenAsync(HttpClient client)
        {
            var tokenResponse = await client.GetAsync("/api/v1/antiforgery/token");
            tokenResponse.EnsureSuccessStatusCode();
            using var tokenJson = JsonDocument.Parse(await tokenResponse.Content.ReadAsStringAsync());
            var csrfToken = tokenJson.RootElement.GetProperty("token").GetString();
            Assert.False(string.IsNullOrWhiteSpace(csrfToken));
            return csrfToken!;
        }

        private sealed class TestMetadataService : IAudiobookMetadataService
        {
            private readonly IAudiobookMetadataService _inner;
            private readonly Func<Func<Task<AudiobookMetadataEnvelope?>>, Task<AudiobookMetadataEnvelope?>> _aroundGetMetadata;

            public TestMetadataService(
                IAudiobookMetadataService inner,
                Func<Func<Task<AudiobookMetadataEnvelope?>>, Task<AudiobookMetadataEnvelope?>> aroundGetMetadata)
            {
                _inner = inner;
                _aroundGetMetadata = aroundGetMetadata;
            }

            public Task<AudiobookMetadataEnvelope?> GetMetadataAsync(string asin, string region = "us", bool cache = true) =>
                _aroundGetMetadata(() => _inner.GetMetadataAsync(asin, region, cache));

            public Task<AudibleBookResponse?> GetAudibleMetadataAsync(string asin, string region = "us", bool cache = true) =>
                _inner.GetAudibleMetadataAsync(asin, region, cache);
        }
    }
}
