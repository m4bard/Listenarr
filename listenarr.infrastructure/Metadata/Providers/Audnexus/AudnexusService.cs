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
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;

namespace Listenarr.Infrastructure.Metadata.Providers.Audnexus
{
    /// <summary>
    /// Service for fetching audiobook metadata from Audnexus API
    /// API Documentation: https://audnex.us/
    /// </summary>
    public class AudnexusService : IAudnexusService
    {
        private readonly HttpClient _httpClient;
        private readonly ILogger<AudnexusService> _logger;
        private const string BASE_URL = "https://api.audnex.us";

        public AudnexusService(HttpClient httpClient, ILogger<AudnexusService> logger)
        {
            _httpClient = httpClient;
            _logger = logger;

            // Set default headers
            _httpClient.DefaultRequestHeaders.Add("Accept", "application/json");
            _httpClient.DefaultRequestHeaders.Add("User-Agent", "Listenarr/1.0.0.0");
        }

        /// <summary>
        /// Fetches audiobook metadata from Audnexus by ASIN
        /// </summary>
        /// <param name="asin">The Amazon/Audible ASIN</param>
        /// <param name="region">The region code (default: us)</param>
        /// <param name="seedAuthors">Whether to seed authors of book (default: true)</param>
        /// <param name="update">Have server check for updated data upstream (default: false)</param>
        /// <returns>Audiobook metadata from Audnexus</returns>
        public async Task<AudnexusBookResponse?> GetBookMetadataAsync(string asin, string region = "us", bool seedAuthors = true, bool update = false)
        {
            try
            {
                var seedAuthorsParam = seedAuthors ? "1" : "0";
                var updateParam = update ? "1" : "0";
                var url = $"{BASE_URL}/books/{asin}?region={region}&seedAuthors={seedAuthorsParam}&update={updateParam}";

                _logger.LogInformation("Fetching audiobook metadata from Audnexus: SeedAuthors={SeedAuthors} Update={Update}", seedAuthors, update);

                var response = await _httpClient.GetAsync(url);

                if (!response.IsSuccessStatusCode)
                {
                    // Records a failed lookup for the missing-image marker; 404 and 410 are ignored there.
                    MetadataLookupFailureScope.ReportFailure(response.StatusCode);

                    // The same division the Audible client draws, because the walk that calls
                    // both cannot tell which one gave it the null. Only a provider that was
                    // asked and says there is no such record may become null; every other
                    // status means the request did not get an answer.
                    if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
                    {
                        _logger.LogWarning("Audnexus has no record ({StatusCode}) for ASIN {Asin}",
                            response.StatusCode, LogRedaction.SanitizeText(asin));
                        return null;
                    }

                    if (response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.Forbidden)
                    {
                        var retryAfter = ReadRetryAfter(response);
                        _logger.LogWarning(
                            "Audnexus asked for less traffic ({StatusCode}) for ASIN {Asin}; retry after {RetryAfter}",
                            response.StatusCode,
                            LogRedaction.SanitizeText(asin),
                            retryAfter?.ToString() ?? "unspecified");
                        throw new MetadataProviderThrottledException(
                            "Audnexus asked for less traffic",
                            retryAfter);
                    }

                    _logger.LogWarning("Audnexus API returned status code {StatusCode} for ASIN {Asin}",
                        response.StatusCode, LogRedaction.SanitizeText(asin));
                    throw new HttpRequestException(
                        $"Audnexus did not answer (status {(int)response.StatusCode})",
                        null,
                        response.StatusCode);
                }

                var json = await response.Content.ReadAsStringAsync();

                _logger.LogDebug("Audnexus book response: Status={StatusCode} Length={Length}", (int)response.StatusCode, json.Length);

                var options = new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true,
                    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
                };

                AudnexusBookResponse? result = null;
                try
                {
                    result = JsonSerializer.Deserialize<AudnexusBookResponse>(json, options);
                }
                catch (JsonException jsonEx)
                {
                    MetadataLookupFailureScope.ReportFailure();
                    _logger.LogError("JSON deserialization failed for Audnexus book: Line={Line} Position={Position}", jsonEx.LineNumber, jsonEx.BytePositionInLine);
                    return null;
                }

                if (result != null)
                {
                    _logger.LogInformation("Successfully fetched metadata for ASIN {Asin} from Audnexus",
                        LogRedaction.SanitizeText(asin));
                }
                else
                {
                    _logger.LogWarning("Audnexus deserialization returned null for ASIN {Asin}", LogRedaction.SanitizeText(asin));
                }

                return result;
            }
            catch (MetadataProviderThrottledException)
            {
                // Raised above, inside this try, and the catch-all below would swallow it.
                throw;
            }
            catch (HttpRequestException ex)
            {
                // A refused connection, a name that will not resolve, a status that was not an
                // answer. None of them is evidence about the book.
                MetadataLookupFailureScope.ReportFailure();
                _logger.LogWarning(ex, "Audnexus request failed for ASIN {Asin}", LogRedaction.SanitizeText(asin));
                throw;
            }
            catch (TaskCanceledException ex)
            {
                // Rewrapped rather than rethrown, like the Audible client: a
                // TaskCanceledException is an OperationCanceledException, and callers above read
                // one of those as "you were asked to stop" rather than "the request did not
                // arrive".
                MetadataLookupFailureScope.ReportFailure();
                _logger.LogWarning(ex, "Audnexus request timed out for ASIN {Asin}", LogRedaction.SanitizeText(asin));
                throw new HttpRequestException("The Audnexus request timed out", ex);
            }
            catch (Exception ex) when (ex is not OperationCanceledException && ex is not OutOfMemoryException && ex is not StackOverflowException)
            {
                MetadataLookupFailureScope.ReportFailure();
                // Still null, deliberately. What is left here is a payload this service could
                // not make sense of, which is a property of the record rather than of the
                // provider, and it will be the same on the next attempt.
                _logger.LogError("Error fetching metadata from Audnexus ({ExceptionType})", ex.GetType().Name);
                return null;
            }
        }

        /// <summary>
        /// The wait the provider named, in either of the two shapes RFC 9110 allows. Null when it
        /// named none, or named one already in the past.
        /// </summary>
        private static TimeSpan? ReadRetryAfter(HttpResponseMessage response)
        {
            var header = response.Headers.RetryAfter;
            if (header == null)
            {
                return null;
            }

            if (header.Delta.HasValue)
            {
                return header.Delta.Value > TimeSpan.Zero ? header.Delta.Value : null;
            }

            if (header.Date.HasValue)
            {
                var wait = header.Date.Value - DateTimeOffset.UtcNow;
                return wait > TimeSpan.Zero ? wait : null;
            }

            return null;
        }

        /// <summary>
        /// Search for authors on Audnexus
        /// </summary>
        /// <param name="name">Author name to search</param>
        /// <param name="region">The region code (default: us)</param>
        /// <returns>Search results from Audnexus</returns>
        public async Task<List<AudnexusAuthorSearchResult>?> SearchAuthorsAsync(string name, string region = "us")
        {
            try
            {
                var url = $"{BASE_URL}/authors?name={Uri.EscapeDataString(name)}&region={region}";
                _logger.LogInformation("Searching Audnexus authors: {Url}", LogRedaction.SanitizeUrl(url));

                var response = await _httpClient.GetAsync(url);

                if (!response.IsSuccessStatusCode)
                {
                    MetadataLookupFailureScope.ReportFailure(response.StatusCode);
                    _logger.LogWarning("Audnexus author search returned status code {StatusCode} for query {Query}",
                        response.StatusCode, LogRedaction.SanitizeText(name));
                    return null;
                }

                var json = await response.Content.ReadAsStringAsync();
                var options = new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true,
                    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
                };

                var result = JsonSerializer.Deserialize<List<AudnexusAuthorSearchResult>>(json, options);

                _logger.LogInformation("Successfully searched Audnexus for author: {Name}, found {Count} results",
                    LogRedaction.SanitizeText(name), result?.Count ?? 0);
                return result;
            }
            catch (Exception ex) when (ex is not OperationCanceledException && ex is not OutOfMemoryException && ex is not StackOverflowException)
            {
                MetadataLookupFailureScope.ReportFailure();
                _logger.LogError("Error searching Audnexus for author ({ExceptionType})", ex.GetType().Name);
                return null;
            }
        }

        /// <summary>
        /// Get author details from Audnexus by ASIN
        /// </summary>
        /// <param name="asin">The author ASIN</param>
        /// <param name="region">The region code (default: us)</param>
        /// <param name="update">Have server check for updated data upstream (default: false)</param>
        /// <returns>Author details from Audnexus</returns>
        public async Task<AudnexusAuthorResponse?> GetAuthorAsync(string asin, string region = "us", bool update = false)
        {
            try
            {
                var updateParam = update ? "1" : "0";
                var url = $"{BASE_URL}/authors/{asin}?region={region}&update={updateParam}";

                _logger.LogInformation("Fetching author from Audnexus: {Url}", LogRedaction.SanitizeUrl(url));

                var response = await _httpClient.GetAsync(url);

                if (!response.IsSuccessStatusCode)
                {
                    MetadataLookupFailureScope.ReportFailure(response.StatusCode);
                    _logger.LogWarning("Audnexus API returned status code {StatusCode} for author ASIN {Asin}",
                        response.StatusCode, LogRedaction.SanitizeText(asin));
                    return null;
                }

                var json = await response.Content.ReadAsStringAsync();
                var options = new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true,
                    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
                };

                var result = JsonSerializer.Deserialize<AudnexusAuthorResponse>(json, options);

                _logger.LogInformation("Successfully fetched author ASIN {Asin} from Audnexus", LogRedaction.SanitizeText(asin));
                return result;
            }
            catch (HttpRequestException ex)
            {
                MetadataLookupFailureScope.ReportFailure();
                _logger.LogError("HTTP error fetching author from Audnexus ({ExceptionType})", ex.GetType().Name);
                return null;
            }
            catch (TaskCanceledException ex)
            {
                MetadataLookupFailureScope.ReportFailure();
                _logger.LogError("Request timed out or was canceled fetching author from Audnexus ({ExceptionType})", ex.GetType().Name);
                return null;
            }
            catch (JsonException ex)
            {
                MetadataLookupFailureScope.ReportFailure();
                _logger.LogError("JSON deserialization error fetching author from Audnexus ({ExceptionType})", ex.GetType().Name);
                return null;
            }
        }

        /// <summary>
        /// Get chapter information for a book from Audnexus
        /// </summary>
        /// <param name="asin">The book ASIN</param>
        /// <param name="region">The region code (default: us)</param>
        /// <param name="update">Have server check for updated data upstream (default: false)</param>
        /// <returns>Chapter information from Audnexus</returns>
        public async Task<AudnexusChapterResponse?> GetChaptersAsync(string asin, string region = "us", bool update = false)
        {
            try
            {
                var updateParam = update ? "1" : "0";
                var url = $"{BASE_URL}/books/{asin}/chapters?region={region}&update={updateParam}";

                _logger.LogInformation("Fetching chapters from Audnexus: {Url}", LogRedaction.SanitizeUrl(url));

                var response = await _httpClient.GetAsync(url);

                if (!response.IsSuccessStatusCode)
                {
                    _logger.LogWarning("Audnexus API returned status code {StatusCode} for chapters of ASIN {Asin}",
                        response.StatusCode, LogRedaction.SanitizeText(asin));
                    return null;
                }

                var json = await response.Content.ReadAsStringAsync();
                var options = new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true,
                    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
                };

                var result = JsonSerializer.Deserialize<AudnexusChapterResponse>(json, options);

                _logger.LogInformation("Successfully fetched chapters for ASIN {Asin} from Audnexus", LogRedaction.SanitizeText(asin));
                return result;
            }
            catch (HttpRequestException ex)
            {
                _logger.LogError("HTTP error fetching chapters from Audnexus ({ExceptionType})", ex.GetType().Name);
                return null;
            }
            catch (TaskCanceledException ex)
            {
                _logger.LogError("Request timed out fetching chapters from Audnexus ({ExceptionType})", ex.GetType().Name);
                return null;
            }
            catch (JsonException ex)
            {
                _logger.LogError("JSON deserialization error fetching chapters from Audnexus ({ExceptionType})", ex.GetType().Name);
                return null;
            }
        }
    }
}

