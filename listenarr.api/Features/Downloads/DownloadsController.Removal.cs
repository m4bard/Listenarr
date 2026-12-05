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

namespace Listenarr.Api.Features.Downloads;

public partial class DownloadsController
{
    /// <summary>
    /// Remove one download through the shared removal workflow, which contacts the download client
    /// and only drops the database record once the client side is settled. The workflow's force flag
    /// is the record-only path, so it is exactly the opt-out that removeFromClient=false asks for.
    /// </summary>
    private async Task<bool> RemoveDownloadAsync(Download download, bool removeFromClient)
    {
        // An empty client id means the record never recorded which client holds the item. Passing
        // null rather than the empty string lets the workflow sweep every enabled client for it.
        var downloadClientId = string.IsNullOrWhiteSpace(download.DownloadClientId)
            ? null
            : download.DownloadClientId;

        return await _downloadService.RemoveFromQueueAsync(download.Id, downloadClientId, force: !removeFromClient);
    }

    /// <summary>
    /// Remove a set of downloads one at a time, reporting per item rather than per sweep. One client
    /// refusing must not abort the rest of the clear, and must not take the record with it either.
    /// </summary>
    private async Task<(List<string> RemovedIds, List<string> KeptIds)> RemoveDownloadsAsync(IEnumerable<Download> downloads, bool removeFromClient)
    {
        var removedIds = new List<string>();
        var keptIds = new List<string>();

        foreach (var download in downloads)
        {
            bool removed;

            try
            {
                removed = await RemoveDownloadAsync(download, removeFromClient);
            }
            catch (Exception ex) when (ex is not OperationCanceledException && ex is not OutOfMemoryException && ex is not StackOverflowException)
            {
                _logger.LogError(ex, "Error removing download {DownloadId} during bulk clear", LogRedaction.SanitizeText(download.Id));
                removed = false;
            }

            if (removed)
            {
                removedIds.Add(download.Id);
            }
            else
            {
                _logger.LogWarning("Kept download record {DownloadId} because the download client did not confirm removal", LogRedaction.SanitizeText(download.Id));
                keptIds.Add(download.Id);
            }
        }

        return (removedIds, keptIds);
    }
}
