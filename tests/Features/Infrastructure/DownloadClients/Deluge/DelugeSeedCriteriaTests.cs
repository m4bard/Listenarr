/*
 * Listenarr - Audiobook Management System
 * Copyright (C) 2024-2026 Listenarr Contributors
 *
 * This program is free software: you can redistribute it and/or modify
 * it under the terms of the GNU Affero General Public License as published
 * by the Free Software Foundation, either version 3 of the License, or
 * (at your option) any later version.
 */

using System.Text.Json;
using Listenarr.Tests.Builders;
using Listenarr.Tests.Common;
using Listenarr.Tests.Mocks.DownloadClients;

namespace Listenarr.Tests.Features.Infrastructure.DownloadClients.Deluge
{
    [Trait("Name", "DelugeSeedCriteriaTests")]
    [Trait("Category", "SeedCriteria")]
    [Trait("Third-Party", "Deluge")]
    public class DelugeSeedCriteriaTests : BaseTests
    {
        private const string MagnetUri = "magnet:?xt=urn:btih:0123456789012345678901234567890123456789";
        private DownloadClientConfiguration _client = null!;

        public override async Task InitializeAsync()
        {
            await base.InitializeAsync();
            _client = await _downloadClientConfigurationRepository.SaveAsync(new DownloadClientConfigurationBuilder()
                .WithId("deluge-seed-1")
                .WithName("Deluge")
                .WithType("deluge")
                .WithHost("localhost")
                .WithPort(8112)
                .WithPassword("deluge")
                .Build());
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task AddAsync_WhenIndexerHasSeedRatio_SendsStopAtRatioInAddOptions(bool magnet)
        {
            var indexer = await _indexerRepository.AddAsync(new IndexerBuilder()
                .WithName("Hit and Run Tracker")
                .WithType("Torrent")
                .WithSeedRatio(1.5)
                .Build());

            var options = await AddThroughGatewayAsync(CreateSubmission(indexer.Id, magnet), magnet);

            Assert.True(options.GetProperty("stop_at_ratio").GetBoolean());
            Assert.Equal(1.5, options.GetProperty("stop_ratio").GetDouble());
            // Stopping, not removing: Listenarr still has to import the finished download, so
            // remove_at_ratio is sent explicitly rather than left to the user's global setting.
            Assert.True(options.TryGetProperty("remove_at_ratio", out var removeAtRatio), "remove_at_ratio must be sent with a stop ratio");
            Assert.False(removeAtRatio.GetBoolean());
        }

        [Fact]
        public async Task AddAsync_WhenIndexerHasNoSeedCriteria_LeavesDelugeRatioDefaultsAlone()
        {
            var indexer = await _indexerRepository.AddAsync(new IndexerBuilder()
                .WithName("No Seed Criteria Indexer")
                .WithType("Torrent")
                .Build());

            var options = await AddThroughGatewayAsync(CreateSubmission(indexer.Id, magnet: false), magnet: false);

            Assert.False(options.TryGetProperty("stop_at_ratio", out _));
            Assert.False(options.TryGetProperty("stop_ratio", out _));
            Assert.False(options.TryGetProperty("remove_at_ratio", out _));
        }

        [Fact]
        public async Task AddAsync_WhenIndexerHasSeedTimeOnly_SendsNoRatioOptions()
        {
            // Deluge has no per-torrent seed time option (TorrentOptions only carries
            // stop_at_ratio, stop_ratio and remove_at_ratio), so a seed-time-only indexer
            // must not be translated into an invented ratio.
            var indexer = await _indexerRepository.AddAsync(new IndexerBuilder()
                .WithName("Seed Time Tracker")
                .WithType("Torrent")
                .WithSeedTime(4320)
                .Build());

            var options = await AddThroughGatewayAsync(CreateSubmission(indexer.Id, magnet: false), magnet: false);

            Assert.False(options.TryGetProperty("stop_at_ratio", out _));
            Assert.False(options.TryGetProperty("stop_ratio", out _));
            Assert.False(options.TryGetProperty("remove_at_ratio", out _));
        }

        [Fact]
        public async Task AddAsync_WhenSeedCriteriaLookupFails_StillAddsWithoutRatioOptions()
        {
            var mock = _provider.GetRequiredService<DelugeApiMock>();
            var rpcClient = _provider.GetRequiredService<DelugeRpcClient>();
            var workflow = new DelugeAddWorkflow(
                rpcClient,
                _provider.GetRequiredService<ILogger<DelugeAdapter>>(),
                new ThrowingSeedCriteriaResolver());

            var result = await workflow.AddAsync(_client, CreateSubmission(indexerId: 42, magnet: false));

            Assert.Equal("ABCDEF1234567890", result.ExternalId);
            var call = Assert.Single(mock.RpcCalls, c => c.Method == "core.add_torrent_file");
            Assert.False(call.Parameters[2].TryGetProperty("stop_at_ratio", out _));
        }

        private async Task<JsonElement> AddThroughGatewayAsync(PreparedTorrentSubmission submission, bool magnet)
        {
            var mock = _provider.GetRequiredService<DelugeApiMock>();
            var gateway = _provider.GetRequiredService<IDownloadClientGateway>();

            var result = await gateway.AddAsync(_client, submission);

            Assert.Equal("ABCDEF1234567890", result.ExternalId);
            var call = Assert.Single(mock.RpcCalls, c => c.Method == (magnet ? "core.add_torrent_magnet" : "core.add_torrent_file"));
            return call.Parameters[magnet ? 1 : 2];
        }

        private static PreparedTorrentSubmission CreateSubmission(int indexerId, bool magnet) => new(
            "Book", "Author", "Book", "test", null, "en", 3, "fixture", "ABCDEF1234567890",
            magnet ? null : [1, 2, 3], magnet ? MagnetUri : null, "Book.torrent", [], indexerId);

        private sealed class ThrowingSeedCriteriaResolver : ISeedCriteriaResolver
        {
            public Task<TorrentSeedConfiguration?> ResolveAsync(int? indexerId, CancellationToken ct = default) =>
                throw new InvalidOperationException("simulated indexer lookup failure");
        }
    }
}
