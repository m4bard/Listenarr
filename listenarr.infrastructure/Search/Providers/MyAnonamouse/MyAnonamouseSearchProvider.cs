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
using System.Text.Json;
using System.Text.RegularExpressions;
using AsyncKeyedLock;
using Microsoft.Extensions.Logging;

namespace Listenarr.Infrastructure.Search.Providers.MyAnonamouse
{
    /// <summary>
    /// Search provider for MyAnonamouse private tracker.
    /// Handles cookie-based authentication, JSON API responses, and optional per-result enrichment.
    /// </summary>
    public class MyAnonamouseSearchProvider : IIndexerSearchProvider
    {
        private readonly ILogger<MyAnonamouseSearchProvider> _logger;
        private readonly HttpClient _httpClient;
        private readonly IIndexerRequestGate _requestGate;
        private readonly IIndexerRepository _indexerRepository;

        public string IndexerType => "MyAnonamouse";

        public MyAnonamouseSearchProvider(
            ILogger<MyAnonamouseSearchProvider> logger,
            HttpClient httpClient,
            IIndexerRequestGate requestGate,
            IIndexerRepository indexerRepository)
        {
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
            _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
            _requestGate = requestGate ?? throw new ArgumentNullException(nameof(requestGate));
            _indexerRepository = indexerRepository ?? throw new ArgumentNullException(nameof(indexerRepository));
        }

        public async Task<IndexerSearchOutcome> SearchAsync(
            Indexer indexer,
            string query,
            string? category,
            SearchRequest? request,
            IndexerSearchContext context,
            CancellationToken cancellationToken)
        {
            var tally = new RequestTally();
            try
            {
                _logger.LogInformation("Searching MyAnonamouse indexer {IndexerId} QueryPresent={QueryPresent}", indexer.Id, !string.IsNullOrWhiteSpace(query));

                // Parse mam_id from AdditionalSettings (robust: case-insensitive and nested)
                var mamId = MyAnonamouseHelper.TryGetMamId(indexer.AdditionalSettings);

                if (string.IsNullOrEmpty(mamId))
                {
                    _logger.LogWarning("MyAnonamouse indexer {IndexerId} missing mam_id", indexer.Id);
                    return Failed(indexer, tally.Sent, "missing mam_id");
                }

                var searchUri = MyAnonamouseRequestFactory.BuildSearchUri(indexer, query, request);
                using var disposableClient = _httpClient.BaseAddress == null
                    ? MyAnonamouseHelper.CreateAuthenticatedHttpClient(mamId, indexer.Url)
                    : null;
                HttpClient httpClientToUse = disposableClient ?? _httpClient;
                var addCookieHeader = _httpClient.BaseAddress != null;

                var diagnostic = HttpDiagnosticContext.Create(HttpDiagnosticOperation.MamSearch, searchUri.OriginalString, [mamId, indexer.ApiKey]);
                _logger.LogDebug("MyAnonamouse search: {Destination} SessionCookiePresent={SessionCookiePresent}", diagnostic.Destination, true);
                var started = System.Diagnostics.Stopwatch.GetTimestamp();

                // Each hop is one gate call: the first carries the query kind, every followed hop is a redirect.
                var searchResult = await IndexerHttpDispatch.SendFollowingRedirectsAsync(
                    _requestGate,
                    new IndexerRequestContext(indexer.Id, context.Origin, context.QueryKind, context.CycleAllowance),
                    httpClientToUse,
                    uri =>
                    {
                        var outgoing = MyAnonamouseRequestFactory.CreateSearchRequest(uri, mamId, addCookieHeader);
                        HttpDiagnosticContext.Create(HttpDiagnosticOperation.MamSearch, uri.OriginalString, [mamId, indexer.ApiKey]).Apply(outgoing);
                        return outgoing;
                    },
                    searchUri,
                    _logger,
                    tally.CountSent,
                    cancellationToken);
                if (searchResult is IndexerRequestResult.Deferred searchDeferred)
                {
                    tally.Defer(searchDeferred.Deferral);
                    return Deferred(indexer, Array.Empty<IndexerSearchResult>(), tally);
                }

                using var response = ((IndexerRequestResult.Sent)searchResult).Response;
                _logger.LogDebug("MyAnonamouse search completed: Status={StatusCode} DurationMs={DurationMs}", (int)response.StatusCode, System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                if (!response.IsSuccessStatusCode)
                {
                    _logger.LogWarning("MyAnonamouse returned status {Status}", response.StatusCode);
                    _logger.LogDebug("MyAnonamouse error response content omitted");
                    return Failed(indexer, tally.Sent, $"status {(int)response.StatusCode}");
                }

                // Capture and persist an updated mam_id cookie if the tracker provided one in Set-Cookie
                try
                {
                    var newMam = MyAnonamouseHelper.TryExtractMamIdFromResponse(response);
                    if (!string.IsNullOrEmpty(newMam) && !string.Equals(newMam, mamId, StringComparison.Ordinal))
                    {
                        _logger.LogInformation("MyAnonamouse: received updated mam_id from response for indexer {IndexerId}", indexer.Id);
                        var idx = await _indexerRepository.GetByIdAsync(indexer.Id);
                        if (idx != null)
                        {
                            idx.AdditionalSettings = MyAnonamouseHelper.UpdateMamIdInAdditionalSettings(idx.AdditionalSettings, newMam);
                            await _indexerRepository.UpdateAsync(idx);
                            mamId = newMam;
                        }
                    }
                }
                catch (Exception exMam) when (exMam is not OperationCanceledException && exMam is not OutOfMemoryException && exMam is not StackOverflowException)
                {
                    _logger.LogDebug("Failed to persist updated mam_id from MyAnonamouse response ({ExceptionType})", exMam.GetType().Name);
                }

                var jsonResponse = await response.Content.ReadAsStringAsync();
                _logger.LogDebug("MyAnonamouse response length: {Length}", jsonResponse.Length);
                var results = MyAnonamouseResponseParser.Parse(jsonResponse, indexer, _logger, request?.MyAnonamouse?.FreeleechWedge);

                // Optional per-result enrichment: fetch individual item pages to populate missing fields
                try
                {
                    // Respect global IncludeEnrichment and per-indexer MyAnonamouse options
                    var mamRequestOptions = request?.MyAnonamouse;
                    var shouldEnrich = request?.IncludeEnrichment == true && mamRequestOptions?.EnrichResults == true;
                    if (shouldEnrich)
                    {
                        var enrichTop = mamRequestOptions!.EnrichTopResults ?? 3;
                        await EnrichMyAnonamouseResultsAsync(
                            indexer, results, enrichTop, mamId, httpClientToUse, context, tally, cancellationToken);
                    }
                }
                catch (Exception exEnrich) when (exEnrich is not OperationCanceledException && exEnrich is not OutOfMemoryException && exEnrich is not StackOverflowException)
                {
                    _logger.LogWarning("MyAnonamouse enrichment step failed ({ExceptionType})", exEnrich.GetType().Name);
                }

                _logger.LogInformation("MyAnonamouse returned {Count} results", results.Count);

                // A deferred detail request ends the search with the results already found.
                if (tally.Deferral != null)
                {
                    return Deferred(indexer, results, tally);
                }

                return new IndexerSearchOutcome(indexer.Id, IndexerSearchStatus.Completed, results, tally.Sent);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return new IndexerSearchOutcome(indexer.Id, IndexerSearchStatus.Cancelled, Array.Empty<IndexerSearchResult>(), tally.Sent);
            }
            catch (OperationCanceledException ex)
            {
                // The caller's token is not cancelled, so this is the HttpClient's per-request timeout.
                _logger.LogWarning("Timed out searching MyAnonamouse indexer {IndexerId} ({ExceptionType})", indexer.Id, ex.GetType().Name);
                return Failed(indexer, tally.Sent, "timeout");
            }
            catch (Exception ex) when (ex is not OutOfMemoryException && ex is not StackOverflowException)
            {
                var failure = ExceptionLogDiagnostics.Describe(ex);
                _logger.LogError("Error searching MyAnonamouse indexer {IndexerId} ({ExceptionType}) Status={StatusCode} Line={Line} Position={Position}", indexer.Id, failure.Type, failure.HttpStatus, failure.Line, failure.Position);
                return Failed(indexer, tally.Sent, "error");
            }
        }

        private static IndexerSearchOutcome Failed(Indexer indexer, int requestsSent, string reason)
        {
            return new IndexerSearchOutcome(
                indexer.Id, IndexerSearchStatus.Failed, Array.Empty<IndexerSearchResult>(), requestsSent, FailureReason: reason);
        }

        private IndexerSearchOutcome Deferred(Indexer indexer, IReadOnlyList<IndexerSearchResult> results, RequestTally tally)
        {
            var deferral = tally.Deferral!.Value;
            _logger.LogInformation("MyAnonamouse search deferred until {Until} ({Reason})", deferral.UntilUtc, deferral.Reason);
            return new IndexerSearchOutcome(indexer.Id, IndexerSearchStatus.Deferred, results, tally.Sent, deferral);
        }

        private async Task<HttpResponseMessage?> SendThroughGateAsync(
            HttpRequestMessage request,
            HttpClient httpClient,
            Indexer indexer,
            IndexerSearchContext context,
            IndexerRequestKind kind,
            RequestTally tally,
            CancellationToken cancellationToken)
        {
            var result = await IndexerHttpDispatch.SendAsync(
                _requestGate,
                new IndexerRequestContext(indexer.Id, context.Origin, kind, context.CycleAllowance),
                httpClient,
                request,
                tally.CountSent,
                cancellationToken);
            if (result is IndexerRequestResult.Deferred deferred)
            {
                tally.Defer(deferred.Deferral);
                return null;
            }

            return ((IndexerRequestResult.Sent)result).Response;
        }

        private async Task EnrichMyAnonamouseResultsAsync(
            Indexer indexer,
            List<IndexerSearchResult> results,
            int topN,
            string? mamId,
            HttpClient httpClient,
            IndexerSearchContext context,
            RequestTally tally,
            CancellationToken cancellationToken)
        {
            if (results == null || results.Count == 0) return;
            if (topN <= 0) return;

            var candidates = results.Where(r => (r.Grabs == 0 || r.Files == 0 || string.IsNullOrEmpty(r.Format) || string.IsNullOrEmpty(r.Language))).Take(topN).ToList();
            if (!candidates.Any()) return;

            _logger.LogDebug("Enriching {Count} MyAnonamouse results (topN={TopN})", candidates.Count, topN);

            using var sem = new AsyncNonKeyedLocker(4);
            var tasks = candidates.Select(async r =>
            {
                using var lockHandle = await sem.LockAsync();
                try
                {
                    // Once one detail request is deferred, the rest would be held back too.
                    if (tally.Deferral != null) return;
                    if (string.IsNullOrEmpty(r.ResultUrl)) return;

                    // Extract torrent ID from result URL
                    var idMatch = Regex.Match(r.ResultUrl, @"/t/(\d+)");
                    if (!idMatch.Success) return;
                    var torrentId = idMatch.Groups[1].Value;

                    // Request JSON detail endpoint
                    var detailUrl = $"{indexer.Url.TrimEnd('/')}/tor/js/loadTorrentJSONBasic.php?id={torrentId}";
                    using var req = new HttpRequestMessage(HttpMethod.Get, detailUrl);
                    req.Headers.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36");
                    req.Headers.Accept.ParseAdd("application/json");
                    if (!string.IsNullOrEmpty(mamId)) req.Headers.Add("Cookie", $"mam_id={mamId}");
                    HttpDiagnosticContext.Create(HttpDiagnosticOperation.MamDetails, detailUrl, [mamId, indexer.ApiKey]).Apply(req);
                    var started = System.Diagnostics.Stopwatch.GetTimestamp();

                    using var resp = await SendThroughGateAsync(
                        req, httpClient, indexer, context, IndexerRequestKind.Enrichment, tally, cancellationToken);
                    if (resp != null) _logger.LogTrace("MyAnonamouse detail response: Status={StatusCode} DurationMs={DurationMs}", (int)resp.StatusCode, System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                    if (resp == null || !resp.IsSuccessStatusCode) return;
                    var json = await resp.Content.ReadAsStringAsync(cancellationToken);

                    // Parse JSON for enrichment fields
                    try
                    {
                        using var detailDocument = JsonDocument.Parse(json);
                        var detail = detailDocument.RootElement;

                        if (detail.TryGetProperty("data", out var dataProp) && dataProp.ValueKind == JsonValueKind.Object)
                        {
                            detail = dataProp;
                        }
                        else if (detail.TryGetProperty("response", out var respProp) && respProp.ValueKind == JsonValueKind.Object)
                        {
                            detail = respProp;
                        }

                        var grabs = 0;
                        var grabKeys = new[] { "grabs", "snatches", "snatched", "snatched_count", "snatches_count", "numgrabs", "num_grabs", "grab_count", "times_completed", "time_completed", "downloaded", "times_downloaded", "completed" };
                        foreach (var gEl in grabKeys.Where(key => detail.TryGetProperty(key, out _)).Select(key => detail.GetProperty(key)))
                        {
                            if (gEl.ValueKind == JsonValueKind.Number)
                            {
                                grabs = gEl.GetInt32();
                                break;
                            }
                            else if (gEl.ValueKind == JsonValueKind.String && int.TryParse(gEl.GetString(), out var gtmp))
                            {
                                grabs = gtmp;
                                break;
                            }
                        }

                        var files = 0;
                        if (detail.TryGetProperty("files", out var filesElem) && filesElem.ValueKind == JsonValueKind.Number)
                        {
                            files = filesElem.GetInt32();
                        }

                        var format = "";
                        if (detail.TryGetProperty("filetype", out var formatElem) && formatElem.ValueKind == JsonValueKind.String)
                        {
                            format = formatElem.GetString() ?? "";
                        }

                        var langCode = "";
                        if (detail.TryGetProperty("lang_code", out var langElem) && langElem.ValueKind == JsonValueKind.String)
                        {
                            langCode = langElem.GetString() ?? "";
                        }

                        // Apply values
                        if (grabs > 0) r.Grabs = grabs;
                        if (files > 0) r.Files = files;
                        if (!string.IsNullOrEmpty(format) && string.IsNullOrEmpty(r.Format)) r.Format = format.ToUpper();
                        if (!string.IsNullOrEmpty(langCode) && (string.IsNullOrEmpty(r.Language) || r.LanguageOrigin == IdentityEvidenceOrigin.ReleaseNameDerived))
                        {
                            var explicitLanguage = SearchResultAttributeParser.ParseLanguageFromCode(langCode);
                            if (!string.IsNullOrEmpty(explicitLanguage))
                            {
                                r.Language = explicitLanguage;
                                r.LanguageOrigin = IdentityEvidenceOrigin.ProviderSupplied;
                            }
                        }

                        _logger.LogDebug("Enriched MyAnonamouse result: Grabs={Grabs} Files={Files} FormatPresent={FormatPresent} LanguagePresent={LanguagePresent}", r.Grabs, r.Files, !string.IsNullOrEmpty(r.Format), !string.IsNullOrEmpty(r.Language));
                    }
                    catch (Exception exParse) when (exParse is not OperationCanceledException && exParse is not OutOfMemoryException && exParse is not StackOverflowException)
                    {
                        _logger.LogDebug("Failed to parse MyAnonamouse detail JSON ({ExceptionType})", exParse.GetType().Name);
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException && ex is not OutOfMemoryException && ex is not StackOverflowException)
                {
                    _logger.LogDebug("Failed to enrich MyAnonamouse result ({ExceptionType})", ex.GetType().Name);
                }
            }).ToArray();

            await Task.WhenAll(tasks);
        }

        // What one search sends and meets. Detail requests run in parallel, so every member is thread-safe.
        private sealed class RequestTally
        {
            private readonly object _deferralLock = new();
            private RequestDeferral? _deferral;
            private int _sent;

            public int Sent => Volatile.Read(ref _sent);

            public RequestDeferral? Deferral
            {
                get
                {
                    lock (_deferralLock)
                    {
                        return _deferral;
                    }
                }
            }

            public void CountSent() => Interlocked.Increment(ref _sent);

            // Keeps the first deferral met.
            public void Defer(RequestDeferral deferral)
            {
                lock (_deferralLock)
                {
                    _deferral ??= deferral;
                }
            }
        }
    }
}
