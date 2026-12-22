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
using Microsoft.Extensions.Logging;

namespace Listenarr.Infrastructure.DownloadClients.Qbittorrent
{
    /// <summary>
    /// Fetches qBittorrent's global ratio/seeding-time preferences, used to resolve a
    /// per-torrent seed limit that is set to "inherit global" (Sonarr parity). Shared between
    /// the item-fetch and queue-poll workflows so both can reach the same seed-limit-aware
    /// <c>CanBeRemoved</c>/<c>CanRemove</c> computation.
    /// <c>Known</c> is true only when all four preference keys were read. An unavailable inherited
    /// seed policy is not proof that a torrent has no limits, so callers must not report a
    /// torrent as movable or removable when it is false.
    /// </summary>
    internal static class QbittorrentGlobalSeedPreferences
    {
        public static async Task<(bool Known, bool GlobalMaxRatioEnabled, float GlobalMaxRatio, bool GlobalMaxSeedingTimeEnabled, long GlobalMaxSeedingTime)> FetchAsync(
            HttpClient httpClient,
            string baseUrl,
            DownloadClientConfiguration client,
            ILogger logger,
            CancellationToken ct)
        {
            var globalMaxRatioEnabled = false;
            var globalMaxRatio = -1f;
            var globalMaxSeedingTimeEnabled = false;
            var globalMaxSeedingTime = -1L;
            var known = false;

            try
            {
                using var prefsResp = await HttpDiagnosticContext.SendQbittorrentAsync(httpClient, HttpMethod.Get, $"{baseUrl}/api/v2/app/preferences", DiagnosticHttpRoute.QbittorrentPreferences, client, ct);
                if (prefsResp.IsSuccessStatusCode)
                {
                    var prefsJson = await prefsResp.Content.ReadAsStringAsync(ct);
                    if (!string.IsNullOrWhiteSpace(prefsJson))
                    {
                        var prefs = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(prefsJson);
                        if (prefs != null
                            && prefs.ContainsKey("max_ratio_enabled")
                            && prefs.ContainsKey("max_ratio")
                            && prefs.ContainsKey("max_seeding_time_enabled")
                            && prefs.ContainsKey("max_seeding_time"))
                        {
                            globalMaxRatioEnabled = prefs.TryGetValue("max_ratio_enabled", out var mre) && mre.GetBoolean();
                            globalMaxRatio = prefs.TryGetValue("max_ratio", out var mr) ? (float)mr.GetDouble() : -1f;
                            globalMaxSeedingTimeEnabled = prefs.TryGetValue("max_seeding_time_enabled", out var mste) && mste.GetBoolean();
                            globalMaxSeedingTime = prefs.TryGetValue("max_seeding_time", out var mst) ? mst.GetInt64() : -1;
                            known = true;
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException && ex is not OutOfMemoryException && ex is not StackOverflowException)
            {
                logger.LogDebug("Failed to fetch qBittorrent preferences for seed limit evaluation, will use conservative defaults Failure={Failure}", ExceptionLogDiagnostics.Describe(ex));
            }

            return (known, globalMaxRatioEnabled, globalMaxRatio, globalMaxSeedingTimeEnabled, globalMaxSeedingTime);
        }
    }
}
