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
using Listenarr.Tests.Common;
using Microsoft.Extensions.Logging.Abstractions;

namespace Listenarr.Tests.Features.Application.Metadata.Core;

/// <summary>
/// Upstream records a failed metadata lookup so a provider outage never writes a missing-image
/// marker. Upstream's clients return null on every failure and report it in their catch-all;
/// the stack's Audible and Audnexus clients raise pushback and transport faults instead, so the
/// report has to be made on those raising paths too. A 404 or 410 is an answer about the record,
/// not a failure, and is the control for each case.
/// </summary>
[Trait("Area", "Metadata")]
[Trait("Name", "MetadataLookupFailureReportingTests")]
[Trait("Category", "Application")]
public sealed class MetadataLookupFailureReportingTests : BaseTests
{
    // A Princess of Mars (corpus.json).
    private const string Asin = "B008DFUGCQ";

    private sealed class AnsweringHandler(Func<HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(answer());
    }

    private sealed class RefusingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
            => throw new HttpRequestException("connection refused");
    }

    private static HttpMessageHandler Answering(HttpStatusCode status) =>
        new AnsweringHandler(() => new HttpResponseMessage(status));

    [Theory]
    [Trait("Scenario", "PushbackAndServerFaultsAreLookupFailures")]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task AudibleClient_RecordsALookupFailure_WhenTheProviderDoesNotAnswer(HttpStatusCode status)
    {
        // Given
        using var http = new HttpClient(Answering(status));
        var client = new AudibleApiClient(http, NullLogger.Instance);
        using var scope = MetadataLookupFailureScope.Begin();

        // When
        var fault = await Record.ExceptionAsync(() => client.GetProductDocumentAsync(Asin, "us", "media"));

        // Then
        Assert.NotNull(fault);
        Assert.True(scope.HasFailure);
    }

    [Theory]
    [Trait("Scenario", "AGenuineMissIsNotALookupFailure")]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Gone)]
    public async Task AudibleClient_RecordsNoFailure_WhenTheProviderSaysThereIsNoSuchRecord(HttpStatusCode status)
    {
        // Given
        using var http = new HttpClient(Answering(status));
        var client = new AudibleApiClient(http, NullLogger.Instance);
        using var scope = MetadataLookupFailureScope.Begin();

        // When
        var document = await client.GetProductDocumentAsync(Asin, "us", "media");

        // Then
        Assert.Null(document);
        Assert.False(scope.HasFailure);
    }

    [Fact]
    [Trait("Scenario", "ATransportFaultIsALookupFailure")]
    public async Task AudibleClient_RecordsALookupFailure_WhenTheRequestNeverArrives()
    {
        // Given
        using var http = new HttpClient(new RefusingHandler());
        var client = new AudibleApiClient(http, NullLogger.Instance);
        using var scope = MetadataLookupFailureScope.Begin();

        // When
        await Assert.ThrowsAsync<HttpRequestException>(() => client.GetProductDocumentAsync(Asin, "us", "media"));

        // Then
        Assert.True(scope.HasFailure);
    }

    [Theory]
    [Trait("Scenario", "PushbackAndServerFaultsAreLookupFailures")]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.BadGateway)]
    public async Task AudnexusService_RecordsALookupFailure_WhenTheProviderDoesNotAnswer(HttpStatusCode status)
    {
        // Given
        using var http = new HttpClient(Answering(status));
        var service = new AudnexusService(http, NullLogger<AudnexusService>.Instance);
        using var scope = MetadataLookupFailureScope.Begin();

        // When
        var fault = await Record.ExceptionAsync(() => service.GetBookMetadataAsync(Asin));

        // Then
        Assert.NotNull(fault);
        Assert.True(scope.HasFailure);
    }

    [Fact]
    [Trait("Scenario", "ATransportFaultIsALookupFailure")]
    public async Task AudnexusService_RecordsALookupFailure_WhenTheRequestNeverArrives()
    {
        // Given
        using var http = new HttpClient(new RefusingHandler());
        var service = new AudnexusService(http, NullLogger<AudnexusService>.Instance);
        using var scope = MetadataLookupFailureScope.Begin();

        // When
        await Assert.ThrowsAsync<HttpRequestException>(() => service.GetBookMetadataAsync(Asin));

        // Then
        Assert.True(scope.HasFailure);
    }

    [Fact]
    [Trait("Scenario", "ATimeoutIsALookupFailure")]
    public async Task AudnexusService_RecordsALookupFailure_WhenTheRequestTimesOut()
    {
        // Given
        using var http = new HttpClient(new AnsweringHandler(
            () => throw new TaskCanceledException("the request was canceled due to timeout")));
        var service = new AudnexusService(http, NullLogger<AudnexusService>.Instance);
        using var scope = MetadataLookupFailureScope.Begin();

        // When
        await Assert.ThrowsAsync<HttpRequestException>(() => service.GetBookMetadataAsync(Asin));

        // Then
        Assert.True(scope.HasFailure);
    }

    [Theory]
    [Trait("Scenario", "AGenuineMissIsNotALookupFailure")]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Gone)]
    public async Task AudnexusService_RecordsNoFailure_WhenTheProviderSaysThereIsNoSuchRecord(HttpStatusCode status)
    {
        // Given
        using var http = new HttpClient(Answering(status));
        var service = new AudnexusService(http, NullLogger<AudnexusService>.Instance);
        using var scope = MetadataLookupFailureScope.Begin();

        // When
        var book = await service.GetBookMetadataAsync(Asin);

        // Then
        Assert.Null(book);
        Assert.False(scope.HasFailure);
    }
}
