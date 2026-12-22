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

using Listenarr.Api.Attributes;
using Listenarr.Application.Common.Exceptions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using System.Text.Json;

namespace Listenarr.Api.Features.Configuration
{
    [ApiController]
    [Route("api/v{version:apiVersion}/configuration")]
    [RequireAdminOrApiKey]
    public class SettingsController : ControllerBase
    {
        private readonly IConfigurationService _configurationService;
        private readonly ILogger<SettingsController> _logger;
        private readonly IHubBroadcaster _hubBroadcaster;
        private readonly IFileNamingService _fileNamingService;
        private readonly IMemoryCache? _cache;

        public SettingsController(
            IConfigurationService configurationService,
            ILogger<SettingsController> logger,
            IHubBroadcaster hubBroadcaster,
            IFileNamingService fileNamingService,
            IMemoryCache? cache = null)
        {
            _configurationService = configurationService;
            _logger = logger;
            _hubBroadcaster = hubBroadcaster;
            _fileNamingService = fileNamingService;
            _cache = cache;
        }

        /// <summary>
        /// Get the current application settings (output paths, naming patterns, webhook URLs, etc.).
        /// </summary>
        [Tags("Settings")]
        [HttpGet("settings")]
        public async Task<ActionResult<ApplicationSettings>> GetApplicationSettings()
        {
            try
            {
                var settings = PrepareApplicationSettingsResponse(await _configurationService.GetApplicationSettingsAsync());
                if (HttpSecurityRequestUtils.ShouldRedactSecretsForCaller(HttpContext))
                {
                    return Ok(ApiResponseRedactor.RedactApplicationSettings(settings));
                }

                return Ok(settings);
            }
            catch (Exception ex) when (ex is not OperationCanceledException && ex is not OutOfMemoryException && ex is not StackOverflowException)
            {
                _logger.LogError("Error retrieving application settings ({ExceptionType})", ex.GetType().Name);
                return StatusCode(500, "Internal server error");
            }
        }

        /// <summary>
        /// Save application settings. Broadcasts the update to all connected realtime clients.
        /// </summary>
        /// <param name="settings">Updated application settings.</param>
        [Tags("Settings")]
        [HttpPost("settings")]
        public async Task<ActionResult<ApplicationSettings>> SaveApplicationSettings([FromBody] ApplicationSettings settings)
        {
            try
            {
                _logger.LogDebug("Saving application settings: NotificationsEnabled={NotificationsEnabled} WebhookCount={WebhookCount} DiscordEnabled={DiscordEnabled} DiscordTokenPresent={DiscordTokenPresent} AdminPasswordPresent={AdminPasswordPresent}",
                    settings.EnableNotifications, settings.Webhooks?.Count ?? 0, settings.DiscordBotEnabled,
                    !string.IsNullOrEmpty(settings.DiscordBotToken), !string.IsNullOrEmpty(settings.AdminPassword));

                if (settings.StalledDownloadTimeoutHours is < 0 or > ApplicationSettings.MaxStalledDownloadTimeoutHours)
                {
                    return BadRequest(new
                    {
                        code = "invalid_stalled_download_timeout",
                        message = $"Stalled download timeout must be between 0 (off) and {ApplicationSettings.MaxStalledDownloadTimeoutHours} hours."
                    });
                }

                if (settings.DownloadClientHistoryLimit < ApplicationSettings.MinDownloadClientHistoryLimit)
                {
                    return BadRequest(new
                    {
                        code = "invalid_download_client_history_limit",
                        message = $"Download client history limit must be at least {ApplicationSettings.MinDownloadClientHistoryLimit}."
                    });
                }

                await _configurationService.SaveApplicationSettingsAsync(settings);
                _cache?.Remove("default-search-region");

                var savedSettings = PrepareApplicationSettingsResponse(settings);
                savedSettings.AdminUsername = null;
                savedSettings.AdminPassword = null;

                await _hubBroadcaster.BroadcastAsync(
                    RealtimeHubTarget.Settings,
                    "SettingsUpdated",
                    ApiResponseRedactor.RedactApplicationSettings(savedSettings));

                _logger.LogDebug("Application settings saved successfully and broadcasted to realtime clients");
                if (HttpSecurityRequestUtils.ShouldRedactSecretsForCaller(HttpContext))
                {
                    return Ok(ApiResponseRedactor.RedactApplicationSettings(savedSettings));
                }

                return Ok(savedSettings);
            }
            catch (ApplicationConflictException ex)
            {
                _logger.LogInformation(
                    "Application settings save rejected because the client version is stale or missing");
                return Conflict(new { code = ex.Code, message = ex.SafeDetail });
            }
            catch (Exception ex) when (ex is not OperationCanceledException && ex is not OutOfMemoryException && ex is not StackOverflowException)
            {
                _logger.LogError("Error saving application settings ({ExceptionType})", ex.GetType().Name);
                return StatusCode(500, new { error = "Failed to save application settings" });
            }
        }

        private static ApplicationSettings PrepareApplicationSettingsResponse(ApplicationSettings settings)
        {
            var clone = JsonSerializer.Deserialize<ApplicationSettings>(JsonSerializer.Serialize(settings))
                ?? new ApplicationSettings();
            clone.AdminUsername = null;
            clone.AdminPassword = null;
            clone.ProwlarrApiKeyEncrypted = null;
            ApiResponseRedactor.RedactEmailPasswordsInPlace(clone);
            return clone;
        }

        /// <summary>
        /// Render the folder, single-file and multi-file naming patterns against a fixed
        /// sample audiobook, through the same renderer import and rename use, so the settings
        /// screen shows what will actually be written instead of an independent approximation.
        /// Patterns are taken from the query string rather than saved settings so the preview
        /// updates for a pattern the operator has typed but not yet saved.
        /// </summary>
        /// <param name="folderPattern">In-progress folder naming pattern.</param>
        /// <param name="filePattern">In-progress single-file naming pattern.</param>
        /// <param name="multiFilePattern">In-progress multi-file naming pattern.</param>
        [Tags("Settings")]
        [HttpGet("naming/examples")]
        public ActionResult<NamingPatternPreview> GetNamingPatternExamples(
            [FromQuery] string? folderPattern,
            [FromQuery] string? filePattern,
            [FromQuery] string? multiFilePattern)
        {
            return Ok(_fileNamingService.PreviewNamingPatterns(folderPattern, filePattern, multiFilePattern));
        }

        /// <summary>
        /// Get the saved Prowlarr import connection metadata used by the Indexers tab.
        /// The API key itself is never returned; callers only receive whether a saved key exists.
        /// </summary>
        [Tags("Settings")]
        [HttpGet("prowlarr-import")]
        public async Task<ActionResult<ProwlarrImportConnectionSettings>> GetProwlarrImportSettings()
        {
            try
            {
                var settings = await _configurationService.GetProwlarrImportSettingsAsync();
                settings.ApiKey = null;
                return Ok(settings);
            }
            catch (Exception ex) when (ex is not OperationCanceledException && ex is not OutOfMemoryException && ex is not StackOverflowException)
            {
                _logger.LogError("Error retrieving saved Prowlarr import settings ({ExceptionType})", ex.GetType().Name);
                return StatusCode(500, "Internal server error");
            }
        }
    }
}
