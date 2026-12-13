using System.Text.Json;
using Listenarr.Application.Common.Exceptions;
using Microsoft.Extensions.Logging;

namespace Listenarr.Infrastructure.Library.Scanning;

public partial class ScanJobProcessor
{
    private sealed record ScanTerminalDecision(
        string Status,
        string? Error,
        bool MoveOwned);

    /// <summary>
    /// Checks that the book may be mutated. A move-owned scan that finds a move or a root
    /// relocation still active is deferred (or superseded) through its handoff instead of
    /// failing; true means that terminal decision is committed and the job is finished.
    /// </summary>
    private async Task<bool> DeferredBehindActiveMoveAsync(ScanJob job, CancellationToken stoppingToken)
    {
        try
        {
            await _moveQueueService.EnsureFilesystemMutationAllowedAsync(
                job.AudiobookId, stoppingToken);
            return false;
        }
        catch (ApplicationConflictException exception) when (
            (exception.Code is "move_already_active" or "root_folder_relocation_active")
            && job.MoveScanHandoffId is Guid handoffId
            && _moveScanHandoffStore != null)
        {
            await CommitTerminalDecisionAsync(job, async commitToken =>
            {
                var deferred = await _moveScanHandoffStore.DeferActiveScanAsync(
                    handoffId, job.Id,
                    job.MoveScanAttemptGeneration, _timeProvider.GetUtcNow(), commitToken);
                return new ScanTerminalDecision(
                    deferred ? "Deferred" : "Superseded",
                    null, MoveOwned: true);
            }, stoppingToken);
            return true;
        }
    }

    private async Task<ScanTerminalDecision> RecordScanCompletionAsync(
        IHistoryRepository historyRepository,
        ScanJob job,
        AudiobookScanResult scanResult,
        string scanRoot,
        CancellationToken cancellationToken)
    {
        var audiobook = scanResult.Audiobook;
        var found = scanResult.AttributedFiles.Count;
        var created = scanResult.CreatedCount;
        var discovered = scanResult.DiscoveredCandidateCount;
        // Move-owned scans keep the plain durable handoff outcome: the handoff store,
        // its lease renewal and its recovery all map back to Completed, so a distinct
        // status here would be overwritten and disagree with the durable record.
        if (job.MoveScanHandoffId.HasValue && _moveScanHandoffStore != null)
        {
            var result = await _moveScanHandoffStore.CompleteAttemptAsync(
                job.MoveScanHandoffId.Value,
                job.MoveScanAttemptGeneration,
                job.Id,
                MoveScanTerminalOutcome.Succeeded,
                error: null,
                found,
                created,
                scanRoot,
                _timeProvider.GetUtcNow(),
                cancellationToken);
            return ToTerminalDecision(result);
        }

        var decision = ToCompletionDecision(
            scanResult.HasDurableAttributedOwnership,
            discovered);
        var correlationId = job.CorrelationId ?? job.Id.ToString("N");
        var idempotencyKey = $"scan:{job.Id:N}:completed";
        var existing = await historyRepository.GetByCorrelationIdAsync(
            correlationId,
            cancellationToken);
        if (existing.Any(history => string.Equals(
                history.IdempotencyKey,
                idempotencyKey,
                StringComparison.Ordinal)))
        {
            return decision;
        }

        var noFilesAccepted = string.Equals(
            decision.Status,
            ScanJobStatuses.CompletedNoFilesAccepted,
            StringComparison.Ordinal);

        await historyRepository.AddAsync(new History
        {
            AudiobookId = audiobook.Id,
            AudiobookTitle = audiobook.Title,
            SourceTitle = audiobook.Title,
            DownloadId = job.DownloadId,
            EventType = HistoryEvents.ScanCompleted,
            Outcome = noFilesAccepted
                ? HistoryOutcome.Skipped
                : HistoryOutcome.Succeeded,
            Source = "LibraryScan",
            Message = noFilesAccepted
                ? $"Library scan completed: {discovered} claimable audio files found, none added to this audiobook"
                : $"Library scan completed: {found} found, {created} created",
            Error = decision.Error,
            Timestamp = _timeProvider.GetUtcNow().UtcDateTime,
            CorrelationId = correlationId,
            IdempotencyKey = idempotencyKey,
            Data = JsonSerializer.Serialize(new
            {
                ScanJobId = job.Id,
                Found = found,
                Created = created,
                Discovered = discovered,
                Path = scanRoot
            })
        }, cancellationToken);
        return decision;
    }

    // The Error for CompletedNoFilesAccepted is shown to users unmasked
    // (ScanJobPublicError.FromInternal(error, status) passes it through), so it must
    // stay composed from counts only: never a path, file name or exception text.
    // Accepted means durably owned, not merely attributed: a file can be attributed and
    // then have its ownership claim rejected, which leaves the book just as empty.
    private static ScanTerminalDecision ToCompletionDecision(
        bool hasDurableAttributedOwnership,
        int discovered) =>
        !hasDurableAttributedOwnership && discovered > 0
            ? new ScanTerminalDecision(
                ScanJobStatuses.CompletedNoFilesAccepted,
                $"Found {discovered} audio file{(discovered == 1 ? string.Empty : "s")} in the scan folder that this audiobook could claim, but none were added to it. Check the files' names, tags and permissions, then rescan.",
                MoveOwned: false)
            : new ScanTerminalDecision(ScanJobStatuses.Completed, null, MoveOwned: false);

    private async Task<ScanTerminalDecision> RecordScanFailureHistoryAsync(
        IHistoryRepository historyRepository,
        ScanJob job,
        Audiobook? audiobook,
        string error,
        CancellationToken cancellationToken)
    {
        if (job.MoveScanHandoffId.HasValue && _moveScanHandoffStore != null)
        {
            var result = await _moveScanHandoffStore.CompleteAttemptAsync(
                job.MoveScanHandoffId.Value,
                job.MoveScanAttemptGeneration,
                job.Id,
                MoveScanTerminalOutcome.Failed,
                error,
                found: 0,
                created: 0,
                job.Path,
                _timeProvider.GetUtcNow(),
                cancellationToken);
            return ToTerminalDecision(result);
        }

        var correlationId = job.CorrelationId ?? job.Id.ToString("N");
        var idempotencyKey = $"scan:{job.Id:N}:failed";
        var existing = await historyRepository.GetByCorrelationIdAsync(
            correlationId,
            cancellationToken);
        if (existing.Any(history => string.Equals(
                history.IdempotencyKey,
                idempotencyKey,
                StringComparison.Ordinal)))
        {
            return new ScanTerminalDecision("Failed", error, MoveOwned: false);
        }

        await historyRepository.AddAsync(new History
        {
            AudiobookId = job.AudiobookId,
            AudiobookTitle = audiobook?.Title,
            SourceTitle = audiobook?.Title,
            DownloadId = job.DownloadId,
            EventType = HistoryEvents.ScanFailed,
            Outcome = HistoryOutcome.Failed,
            Source = "LibraryScan",
            Message = "Library scan failed",
            Error = error,
            Timestamp = _timeProvider.GetUtcNow().UtcDateTime,
            CorrelationId = correlationId,
            IdempotencyKey = idempotencyKey,
            Data = JsonSerializer.Serialize(new { ScanJobId = job.Id, job.Path })
        }, cancellationToken);
        return new ScanTerminalDecision("Failed", error, MoveOwned: false);
    }

    private Task<ScanTerminalDecision> RecordMoveScanSupersededAsync(
        ScanJob job,
        string error,
        CancellationToken cancellationToken) =>
        CommitTerminalDecisionAsync(
            job,
            async commitToken =>
            {
                if (!job.MoveScanHandoffId.HasValue || _moveScanHandoffStore == null)
                {
                    return new ScanTerminalDecision(
                        "Superseded",
                        error,
                        MoveOwned: false);
                }

                var result = await _moveScanHandoffStore.CompleteAttemptAsync(
                    job.MoveScanHandoffId.Value,
                    job.MoveScanAttemptGeneration,
                    job.Id,
                    MoveScanTerminalOutcome.Superseded,
                    error,
                    found: 0,
                    created: 0,
                    scanPath: job.Path,
                    _timeProvider.GetUtcNow(),
                    commitToken);
                return ToTerminalDecision(result);
            },
            cancellationToken);

    private async Task<ScanTerminalDecision> RecordMoveScanFailureAsync(
        IHistoryRepository historyRepository,
        ScanJob job,
        Audiobook? audiobook,
        string error,
        CancellationToken cancellationToken)
    {
        return await CommitTerminalDecisionAsync(
            job,
            commitToken => RecordScanFailureHistoryAsync(
                historyRepository,
                job,
                audiobook,
                error,
                commitToken),
            cancellationToken);
    }

    private async Task<ScanTerminalDecision> CommitTerminalDecisionAsync(
        ScanJob job,
        Func<CancellationToken, Task<ScanTerminalDecision>> persistTerminalDecision,
        CancellationToken cancellationToken)
    {
        ScanTerminalDecision? committedDecision = null;
        await _queue.CommitTerminalJobStatusAsync(
            job.Id,
            async () =>
            {
                committedDecision = await persistTerminalDecision(
                    CancellationToken.None);
                return (
                    committedDecision.Status,
                    committedDecision.Error);
            },
            cancellationToken);
        return committedDecision
            ?? throw new InvalidOperationException(
                "Terminal scan persistence completed without a terminal decision.");
    }

    private static ScanTerminalDecision ToTerminalDecision(MoveScanAttemptResult result) =>
        result.Outcome switch
        {
            MoveScanAttemptOutcome.Completed => new ScanTerminalDecision("Completed", null, MoveOwned: true),
            MoveScanAttemptOutcome.Failed => new ScanTerminalDecision("Failed", result.Error, MoveOwned: true),
            _ => new ScanTerminalDecision(
                "Superseded",
                "A newer move scan attempt owns the durable handoff.",
                MoveOwned: true)
        };

    private void ApplyTerminalStatus(ScanJob job, ScanTerminalDecision decision)
    {
        try
        {
            _queue.UpdateJobStatus(job.Id, decision.Status, decision.Error);
        }
        catch (Exception exception) when (WorkerExceptionClassifier.IsNonFatal(exception))
        {
            _logger.LogDebug(
                exception,
                "Unable to apply terminal scan status {Status} for job {JobId}",
                decision.Status,
                job.Id);
        }
    }
}
