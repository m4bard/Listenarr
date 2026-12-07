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
using Listenarr.Domain.Common;
using Microsoft.Extensions.Logging;
using static Listenarr.Application.Audiobooks.Catalog.AuthorCatalogMapping;

namespace Listenarr.Application.Audiobooks.Catalog
{
    public class AuthorCatalogService : IAuthorCatalogService
    {
        private readonly AudibleService _audibleService;
        private readonly IAudnexusService _audnexusService;
        private readonly IAudiobookRepository _audiobookRepository;
        private readonly ISearchService _searchService;
        private readonly ILogger<AuthorCatalogService> _logger;

        public AuthorCatalogService(
            AudibleService audibleService,
            IAudnexusService audnexusService,
            IAudiobookRepository audiobookRepository,
            ISearchService searchService,
            ILogger<AuthorCatalogService> logger)
        {
            _audibleService = audibleService;
            _audnexusService = audnexusService;
            _audiobookRepository = audiobookRepository;
            _searchService = searchService;
            _logger = logger;
        }

        public async Task<AuthorCatalogFetchResult?> GetCatalogAsync(
            string name,
            string region = "us",
            int limit = 250,
            string? language = null,
            bool forceRefresh = false,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return null;
            }

            // tracker#341 Fix 4 / §5: a role-suffixed byline reaching here from search (no
            // classifier applied on that path before this change) would otherwise be looked up,
            // fetched and cached under its own suffixed name instead of being folded into the
            // real author's existing entry. Every use of normalizedName below -- the author
            // lookup, the direct-catalog fetch and the persisted AuthorCacheEntry's name and
            // key -- flows from this one strip.
            var normalizedName = AuthorCredits.StripRole(name).Trim();
            var normalizedRegion = NormalizeRegion(region);
            var normalizedLanguage = NormalizeLanguage(language);
            var cachedEntry = await ResolvePersistedCacheAsync(normalizedName, normalizedRegion);

            if (!forceRefresh &&
                cachedEntry?.CatalogBooks != null &&
                cachedEntry.CatalogBooks.Count > 0 &&
                !HasLegacySeriesShape(cachedEntry.CatalogBooks))
            {
                return new AuthorCatalogFetchResult
                {
                    Author = MapCachedAuthor(cachedEntry, normalizedName, normalizedRegion),
                    Books = FilterCatalogByLanguage(
                        cachedEntry.CatalogBooks.Select(MapCachedCatalogBook),
                        normalizedLanguage)
                };
            }

            var author = await ResolveAuthorAsync(normalizedName, normalizedRegion, cachedEntry);
            if (author == null || string.IsNullOrWhiteSpace(author.Asin))
            {
                return null;
            }

            var totalLimit = Math.Clamp(limit, 1, 500);
            cancellationToken.ThrowIfCancellationRequested();
            var directCatalogResult = await _audibleService.GetAllBooksByAuthorAsync(
                normalizedName,
                author.Asin,
                totalLimit,
                normalizedRegion,
                language: null);

            var allBooks = directCatalogResult?.Results ?? new List<AudibleSearchResult>();
            var seenKeys = new HashSet<string>(
                allBooks.Select(BuildAuthorCatalogBookKey),
                StringComparer.OrdinalIgnoreCase);

            if (ShouldSupplementWithSearchFallback(allBooks.Count, totalLimit))
            {
                await SupplementWithSearchFallbackAsync(
                    normalizedName,
                    normalizedRegion,
                    null,
                    totalLimit,
                    allBooks,
                    seenKeys,
                    cancellationToken);
            }

            if (allBooks.Count == 0 &&
                cachedEntry?.CatalogBooks != null &&
                cachedEntry.CatalogBooks.Count > 0)
            {
                _logger.LogWarning(
                    "Author catalog refresh produced no books for {Author}; keeping persisted catalog cache",
                    normalizedName);

                return new AuthorCatalogFetchResult
                {
                    Author = MapCachedAuthor(cachedEntry, normalizedName, normalizedRegion),
                    Books = FilterCatalogByLanguage(
                        cachedEntry.CatalogBooks.Select(MapCachedCatalogBook),
                        normalizedLanguage)
                };
            }

            await PersistCatalogAsync(
                cachedEntry,
                normalizedName,
                normalizedRegion,
                author,
                allBooks,
                cancellationToken);

            return new AuthorCatalogFetchResult
            {
                Author = author,
                Books = FilterCatalogByLanguage(allBooks, normalizedLanguage)
            };
        }

        private async Task<AuthorLookupItem?> ResolveAuthorAsync(
            string normalizedName,
            string region,
            AuthorCacheEntry? cachedEntry)
        {
            if (cachedEntry != null && !string.IsNullOrWhiteSpace(cachedEntry.AuthorAsin))
            {
                return MapCachedAuthor(cachedEntry, normalizedName, region);
            }

            var author = await _audibleService.LookupAuthorAsync(normalizedName, region);
            if (!string.IsNullOrWhiteSpace(author?.Asin))
            {
                return author;
            }

            try
            {
                // A scanned ASIN is a pointer to a cache row, never an identity in its own right.
                // The row it reaches is accepted only if that row is this author's; an identity
                // used to be fabricated here out of the scanned ASIN alone when no row existed,
                // and nothing on that path verified anything.
                var cachedByAsin = await ResolveCacheRowByScannedAsinAsync(normalizedName, region);
                if (cachedByAsin != null)
                {
                    return MapCachedAuthor(cachedByAsin, normalizedName, region);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException && ex is not OutOfMemoryException && ex is not StackOverflowException)
            {
                _logger.LogWarning(ex, "Failed to resolve cached author ASIN for {Author}", normalizedName);
            }

            try
            {
                var audnexResults = await _audnexusService.SearchAuthorsAsync(normalizedName, region);

                // Same rule as the metadata lookup, and this site matters more: what it returns
                // is written straight into the author cache. There is no identifier held here to
                // fall back on, so naming the author is the only way in.
                var audnexAuthor = AudnexusAuthorIdentity.Select(audnexResults, normalizedName);

                if (audnexAuthor == null && audnexResults is { Count: > 0 })
                {
                    _logger.LogDebug(
                        "Audnexus returned {Count} candidates for '{Author}' and none of them is that author; leaving the ASIN unresolved",
                        audnexResults.Count,
                        normalizedName);
                }

                if (audnexAuthor != null)
                {
                    return new AuthorLookupItem
                    {
                        Asin = audnexAuthor.Asin,
                        Name = audnexAuthor.Name ?? normalizedName,
                        Image = audnexAuthor.Image,
                        Region = region
                    };
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException && ex is not OutOfMemoryException && ex is not StackOverflowException)
            {
                _logger.LogWarning(ex, "Audnexus author fallback failed for '{Author}'", normalizedName);
            }

            return author;
        }

        private async Task<AuthorCacheEntry?> ResolvePersistedCacheAsync(string normalizedName, string region)
        {
            try
            {
                var cachedByName = await _audiobookRepository.GetCachedAuthorByNameAsync(normalizedName, region);
                if (cachedByName != null)
                {
                    return cachedByName;
                }

                return await ResolveCacheRowByScannedAsinAsync(normalizedName, region);
            }
            catch (Exception ex) when (ex is not OperationCanceledException && ex is not OutOfMemoryException && ex is not StackOverflowException)
            {
                _logger.LogWarning(ex, "Failed to resolve persisted author catalog cache for {Author}", normalizedName);
            }

            return null;
        }

        /// <summary>
        /// Follows the ASIN the author cache associates with this name, in any region, to the
        /// cached row for that ASIN in this region, and keeps the row only when it is this
        /// author's. The ASIN is no longer scanned out of stored library data:
        /// GetAuthorAsinByNameAsync answers only from an explicit name-to-ASIN association in
        /// the author cache, and declines when the name maps to more than one ASIN. Without the
        /// name check this is the rename hazard one call earlier: the row comes back under
        /// somebody else's name and the caller then writes this author's name onto it.
        /// </summary>
        private async Task<AuthorCacheEntry?> ResolveCacheRowByScannedAsinAsync(string normalizedName, string region)
        {
            var authorAsin = await _audiobookRepository.GetAuthorAsinByNameAsync(normalizedName);
            if (string.IsNullOrWhiteSpace(authorAsin))
            {
                return null;
            }

            var cachedByAsin = await _audiobookRepository.GetCachedAuthorByAsinAsync(authorAsin, region);
            if (cachedByAsin == null)
            {
                return null;
            }

            return StringUtils.MatchesAuthorKey(
                cachedByAsin.AuthorNameNormalized,
                cachedByAsin.AuthorName,
                StringUtils.NormalizeAuthorName(normalizedName))
                ? cachedByAsin
                : null;
        }

        private async Task SupplementWithSearchFallbackAsync(
            string authorName,
            string region,
            string? language,
            int totalLimit,
            List<AudibleSearchResult> allBooks,
            HashSet<string> seenKeys,
            CancellationToken cancellationToken)
        {
            try
            {
                var remaining = totalLimit - allBooks.Count;
                if (remaining <= 0)
                {
                    return;
                }

                _logger.LogInformation(
                    "Author catalog fallback search triggered for {Author}. Current catalog count: {Count}",
                    authorName,
                    allBooks.Count);

                var searchResults = await _searchService.IntelligentSearchAsync(
                    authorName,
                    candidateLimit: Math.Clamp(totalLimit * 2, 25, 200),
                    returnLimit: Math.Clamp(totalLimit * 2, 25, 200),
                    region: region,
                    language: language,
                    ct: cancellationToken);

                foreach (var result in searchResults)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    if (!MatchesAuthor(result, authorName))
                    {
                        continue;
                    }

                    var mapped = MapFallbackSearchResult(result);
                    var key = BuildAuthorCatalogBookKey(mapped);
                    if (!seenKeys.Add(key))
                    {
                        continue;
                    }

                    allBooks.Add(mapped);
                    if (allBooks.Count >= totalLimit)
                    {
                        break;
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException && ex is not OutOfMemoryException && ex is not StackOverflowException)
            {
                _logger.LogWarning(ex, "Author catalog fallback search failed for {Author}", authorName);
            }
        }

        private async Task PersistCatalogAsync(
            AuthorCacheEntry? cachedEntry,
            string authorName,
            string region,
            AuthorLookupItem author,
            List<AudibleSearchResult> books,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                // Never rename the resolved row in place. It may have been resolved by an ASIN,
                // and the mutation would reach the database through the upsert even though the
                // row came back untracked. A fresh entry lets the upsert decide which row this
                // write lands on; the resolved row is still worth reading for fallback values.
                var normalizedName = StringUtils.NormalizeAuthorName(authorName);
                var writable = cachedEntry != null && StringUtils.MatchesAuthorKey(
                    cachedEntry.AuthorNameNormalized, cachedEntry.AuthorName, normalizedName);

                var entry = writable ? cachedEntry! : new AuthorCacheEntry();
                entry.AuthorName = string.IsNullOrWhiteSpace(author.Name) ? authorName : author.Name;
                entry.AuthorNameNormalized = normalizedName;
                entry.AuthorAsin = author.Asin;
                entry.Region = region;
                // Fallbacks come off the row only where that row is this author's, which after the
                // check above means entry is that row. A row named for somebody else contributes
                // nothing -- not its name, not its photo, not its biography.
                entry.ImageUrl = author.Image ?? entry.ImageUrl;
                entry.Description ??= author.Description;
                entry.CatalogBooks = books.Select(MapCachedCatalogBook).ToList();
                entry.LastFetchedAt = DateTime.UtcNow;

                await _audiobookRepository.UpsertCachedAuthorAsync(entry);
            }
            catch (Exception ex) when (ex is not OperationCanceledException && ex is not OutOfMemoryException && ex is not StackOverflowException)
            {
                _logger.LogWarning(ex, "Failed to persist author catalog cache for {Author}", authorName);
            }
        }

    }
}
