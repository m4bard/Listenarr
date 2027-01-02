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
export interface BaseSearchResult {
  id: string
  title: string
  artist: string
  album: string
  category: string
  source: string
  sourceLink?: string
  publishedDate: string
  format: string
  formatOrigin?: string // 'ReleaseNameDerived' when format was guessed from the title or description
  score?: number
}

export interface OpenLibraryBook {
  key: string
  title: string
  // OpenLibrary sometimes returns `author_name` as an array, other times a single string
  author_name?: string[] | string
  author_key?: string[]
  first_publish_year?: number
  isbn?: string[]
  edition_key?: string[]
  cover_edition_key?: string
  publisher?: string[]
  cover_i?: number
  edition_count?: number
  language?: string[]
  subject?: string[]
  ebook_access?: 'public' | 'borrowable' | 'printdisabled' | 'no_ebook'
  has_fulltext?: boolean
  public_scan_b?: boolean
  seriesList?: string[]
}

export interface IndexerSearchResult extends BaseSearchResult {
  downloadReference?: string
  size: number
  seeders?: number
  leechers?: number
  magnetLink: string
  torrentUrl: string
  nzbUrl: string
  downloadType: string // "Torrent", "Usenet", or "DDL"
  quality?: string
  resultUrl?: string // Canonical indexer page for the result
}

export interface MetadataSearchResult extends BaseSearchResult {
  description?: string
  subtitle?: string
  publisher?: string
  language?: string
  runtime?: number
  narrator?: string
  imageUrl?: string
  asin?: string
  isbn?: string
  series?: string
  seriesNumber?: string
  seriesAsin?: string
  seriesList?: string[]
  genres?: string[] // Genres from metadata sources (e.g., Audible)
  productUrl?: string // Direct link to Amazon/Audible product page
  isEnriched?: boolean
  metadataSource?: string // Which metadata API enriched this result
  // Audible-style fields (when backend returns Audible-shaped JSON)
  authors?: AudibleAuthor[]
  narrators?: AudibleNarrator[]
  lengthMinutes?: number
  link?: string
  releaseDate?: string
  publishDate?: string
}

// Legacy SearchResult interface - kept for backwards compatibility
// Combines both indexer and metadata properties
export interface SearchResult extends BaseSearchResult {
  downloadReference?: string
  // Indexer-specific properties
  thumbnailRetentionDays?: number
  size: number
  seeders?: number
  leechers?: number
  grabs?: number
  files?: number
  magnetLink: string
  torrentUrl: string
  nzbUrl: string
  downloadType: string // "Torrent", "Usenet", or "DDL"
  quality?: string
  resultUrl?: string // Canonical indexer page for the result
  indexerFlags?: string[] // Release flags advertised by the tracker (freeleech, internal, scene, ...)

  // Metadata-specific properties
  description?: string
  subtitle?: string
  publisher?: string
  language?: string
  runtime?: number
  narrator?: string
  imageUrl?: string
  asin?: string
  isbn?: string
  series?: string
  seriesNumber?: string
  seriesAsin?: string
  seriesList?: string[]
  genres?: string[] // Genres from metadata sources (e.g., Audible)
  productUrl?: string // Direct link to Amazon/Audible product page
  isEnriched?: boolean
  metadataSource?: string // Which metadata API enriched this result
  region?: string // Audible region the result was found in (e.g. 'fr', 'us')
  // Audible-style fields
  authors?: AudibleAuthor[]
  narrators?: AudibleNarrator[]
  lengthMinutes?: number
  link?: string
  releaseDate?: string
  publishDate?: string
}

export interface Download {
  id: string
  title: string
  artist: string
  album: string
  originalUrl: string
  status:
    | 'Queued'
    | 'Downloading'
    | 'Paused'
    | 'Completed'
    | 'Failed'
    | 'Processing'
    | 'Ready'
    | 'Moved'
    | 'ImportPending'
    | 'ImportBlocked'
  progress: number
  totalSize: number
  downloadedSize: number
  downloadPath: string
  finalPath: string
  startedAt: string
  completedAt?: string
  errorMessage?: string
  downloadClientId: string
  metadata: Record<string, unknown>
  // Optional link to an audiobook record when the download was queued for a specific audiobook
  audiobookId?: number
}

export interface QueueItem {
  id: string
  title: string
  audiobookId?: number
  author?: string
  series?: string
  seriesNumber?: string
  quality: string
  language?: string
  status: string // downloading, paused, queued, completed, failed
  progress: number // 0-100
  size: number // in bytes
  downloaded: number // in bytes
  downloadSpeed: number // bytes per second
  eta?: number // seconds remaining
  indexer?: string
  downloadClient: string
  downloadClientId: string
  downloadClientType: string
  addedAt: string
  errorMessage?: string
  isStaleSnapshot?: boolean
  snapshotState?: string
  snapshotFailureReason?: string
  snapshotAgeSeconds?: number
  snapshotRefreshedAt?: string
  canPause: boolean
  canRemove: boolean
  seeders?: number
  leechers?: number
  ratio?: number
  remotePath?: string // Path as seen by download client
  localPath?: string // Path translated for Listenarr
}

export interface QueueClientStatus {
  clientId: string
  clientName: string
  clientType: string
  snapshotState: string
  isStaleSnapshot: boolean
  isUnavailable: boolean
  snapshotFailureReason?: string
  snapshotAgeSeconds?: number
  snapshotRefreshedAt?: string
  itemCount: number
}

export interface QueueSnapshot {
  items: QueueItem[]
  clients: QueueClientStatus[]
  generatedAt: string
  hasStaleData: boolean
  hasUnavailableClients: boolean
}

export type QueueUpdatePayload = QueueSnapshot | QueueItem[]

export interface ApiConfiguration {
  id: string
  name: string
  baseUrl: string
  apiKey: string
  type: 'torrent' | 'nzb' | 'metadata' | 'search' | 'other'
  isEnabled: boolean
  priority: number
  headers: Record<string, string>
  parameters: Record<string, string>
  rateLimitPerMinute?: string
  createdAt: string
  lastUsed?: string
}

export interface DownloadClientConfiguration {
  id: string
  name: string
  type: 'qbittorrent' | 'transmission' | 'deluge' | 'sabnzbd' | 'nzbget'
  host: string
  port: number
  username: string
  password: string
  downloadPath: string
  useSSL: boolean
  isEnabled: boolean
  // Selection order between clients of the same protocol. Lower wins; clients sharing
  // the lowest value are used in turn. 1 to 50, defaulting to 1.
  priority?: number
  removeCompletedDownloads?: string // "none", "remove", "remove_and_delete"
  // Client-specific settings. Use `DownloadClientSettings` for typed access
  settings: DownloadClientSettings
  // Optional persisted last test result (true = success, false = failure)
  lastTestSuccessful?: boolean
}

// A download client's persisted failure status. A client with no entry has never failed or
// has fully recovered. Times are UTC.
export interface DownloadClientStatus {
  clientId: string
  // Rung on the backoff ladder, 1 to 5. Zero never appears: a recovered client has no entry.
  escalationLevel: number
  initialFailure: string | null
  mostRecentFailure: string | null
  // Selection avoids the client until this time; null while it is failing but not yet blocked.
  disabledTill: string | null
  isBlocked: boolean
}

export interface DownloadClientSettings {
  apiKey?: string
  urlBase?: string
  category?: string
  postImportCategory?: string
  addPaused?: boolean
  tags?: string
  recentPriority?: string
  initialState?: string
  sequentialOrder?: boolean
  firstAndLastFirst?: boolean
  contentLayout?: string
  // Optional mapping to one or more remote path mapping IDs
  remotePathMappingIds?: number[]
  [key: string]: unknown
}

export interface RemotePathMapping {
  id: number
  downloadClientId: string
  name?: string
  remotePath: string
  localPath: string
  createdAt: string
  updatedAt: string
}

export interface RootFolder {
  id: number
  name: string
  path: string
  pathSyntax?: 'Windows' | 'Unix' | null
  isDefault: boolean
  createdAt?: string
  updatedAt?: string | null
  caseSensitivityMode?: 'Auto' | 'Sensitive' | 'Insensitive'
  resolvedCaseSensitivity?: 'Unknown' | 'Sensitive' | 'Insensitive'
  pathIdentityState?: 'Valid' | 'Conflict' | 'Unavailable'
  storageState?:
    | 'Healthy'
    | 'Limited'
    | 'Missing'
    | 'Changed'
    | 'Unavailable'
    | 'Unconfirmed'
    | 'Initializing'
    | 'InitializationFailed'
  storageReason?:
    | 'None'
    | 'PathMissing'
    | 'ForeignPathSyntax'
    | 'AccessDenied'
    | 'IdentityUnsupported'
    | 'IdentityMismatch'
    | 'IdentityUnstable'
    | 'FilesystemSemanticsUnavailable'
    | 'FilesystemSemanticsChanged'
    | 'MutationSemanticsUnproven'
    | 'ReadOnlyFilesystem'
    | 'MutationCapabilityUnavailable'
    | 'NoAuthorizedIdentity'
    | 'InvalidPath'
    | 'Initializing'
    | 'InitializationFailed'
    | 'Unknown'
  storageMessage?: string | null
  storageDetail?: string | null
  canConfirmCurrentFolder?: boolean
  canChangePath?: boolean
  canReadFilesystem?: boolean
  canScanFilesystem?: boolean
  canPublishNewFiles?: boolean
  canMutateFilesystem?: boolean
  canRetireSource?: boolean
  canRetireAfterVerifiedCopy?: boolean
  /** @deprecated Compatibility value only; use current storage capability fields. */
  weakStorageSourceCleanupPolicy?: 'RetainSource' | 'DeleteSourceAfterVerifiedCopy'
  /** @deprecated Revision of the legacy setting; does not authorize source deletion. */
  weakStoragePolicyRevision?: number
  confirmationToken?: string | null
  activeRelocation?: RootFolderPathChangeResult | null
  freeSpaceBytes?: number | null
  totalSpaceBytes?: number | null
}

export interface AudiobookDeleteCapabilities {
  canRemoveFromLibrary: boolean
  canDeleteTrackedFiles: boolean
  canDeleteFolder: boolean
  reason?: string | null
  fallbackAction: 'RemoveFromLibraryOnly'
}

export interface WeakStorageMissingFileCandidate {
  id: string
  audiobookFileId: number
  path: string
}

export interface WeakStorageMissingFilesResponse {
  scanToken?: string | null
  expiresAt?: string | null
  items: WeakStorageMissingFileCandidate[]
}

export type RootFolderRelocationSkipReasonCode =
  | 'Unknown'
  | 'InvalidStoredPath'
  | 'SourceSemanticsUnavailable'
  | 'TargetPathInvalid'
  | 'TargetIdentityCollision'
  | 'TargetIdentityUnresolvedConflict'

export interface RootFolderRelocationSkippedItem {
  audiobookId: number
  reasonCode: RootFolderRelocationSkipReasonCode
}

export interface RootFolderMetadataRepairCollisionFile {
  audiobookFileId: number
  audiobookId: number
  relativePath: string
  canRemove: boolean
}

export interface RootFolderMetadataRepairCollisionGroup {
  targetRelativePath: string
  files: RootFolderMetadataRepairCollisionFile[]
}

export interface RootFolderMetadataRepairDetails {
  relocationId: string
  audiobookId: number
  audiobookTitle: string
  reasonCode: RootFolderRelocationSkipReasonCode
  collisionGroups: RootFolderMetadataRepairCollisionGroup[]
}

export interface RootFolderPathChangeResult {
  relocationId?: string | null
  rootFolderId: number | null
  currentPath: string
  targetPath: string
  status: 'Pending' | 'Running' | 'NeedsAttention' | 'Completed' | 'Failed'
  totalJobs: number
  completedJobs: number
  error?: string | null
  targetIdentityEnrollmentState: 'NotRequired' | 'Authorized' | 'Unavailable'
  skippedAudiobookIds?: number[] | null
  mode?: 'Relocate' | 'MetadataOnly'
  skippedItems?: RootFolderRelocationSkippedItem[] | null
  canAbandon?: boolean
}

export interface TranslatePathRequest {
  downloadClientId: string
  remotePath: string
}

export interface TranslatePathResponse {
  downloadClientId: string
  remotePath: string
  localPath: string
  translated: boolean
}

// The channels a notification subscriber can be enabled for. Matches
// listenarr.domain/Notifications/NotificationChannel.cs; "Test" is not selectable here because it
// is reached through the Test button, not delivered on a real event.
export type NotificationChannel =
  | 'Grab'
  | 'Download'
  | 'DownloadFailed'
  | 'BookAdded'
  | 'BookAvailable'
  | 'Rename'

// One configured custom script: an executable Listenarr runs when an event on one of its enabled
// channels is published. Matches listenarr.domain/Configuration/CustomScriptConfiguration.cs.
export interface CustomScriptConfiguration {
  id: string
  name: string
  path: string
  channels: NotificationChannel[]
  isEnabled: boolean
}

// One configured email notification target. Matches
// listenarr.domain/Configuration/EmailConfiguration.cs, whose field set follows Readarr's
// EmailSettings.
export interface EmailConfiguration {
  id: string
  name: string
  server: string
  port: number
  requireEncryption: boolean
  username: string
  // The stored password is never sent to this page in the clear: a settings read replaces it with
  // the redaction sentinel, and sending the sentinel back on save keeps the stored value. See
  // ApiResponseRedactor.RedactedValue and ConfigurationService.PreserveRedactedEmailPasswords.
  password: string
  from: string
  to: string[]
  cc: string[]
  bcc: string[]
  channels: NotificationChannel[]
  isEnabled: boolean
}

export interface ApplicationSettings {
  version: number
  outputPath: string
  folderNamingPattern: string
  fileNamingPattern: string
  multiFileNamingPattern: string
  enableMetadataProcessing: boolean
  embedCoverArtInAudioFiles: boolean
  audnexusApiUrl: string
  maxConcurrentDownloads: number
  unmatchedScanConcurrency?: number
  pollingIntervalSeconds?: number
  // How many seconds a download must be observed as complete by the client before finalization begins
  downloadCompletionStabilitySeconds?: number
  // Retry/backoff settings used by the server when a finalized download's source file is not yet present
  missingSourceRetryInitialDelaySeconds?: number
  missingSourceMaxRetries?: number
  enableNotifications: boolean

  // How long an automatic backup is kept, in days. Manual backups are never swept.
  // 28 matches Readarr, Sonarr and Prowlarr. Zero or less keeps everything.
  backupRetentionDays?: number
  allowedFileExtensions: string[]
  importBlacklistExtensions?: string[]
  // Automatically extract archive files found during library import and completed-download import
  extractArchives?: boolean
  // Action to perform for completed downloads.
  completedFileAction?: 'none' | 'move' | 'copy' | 'hardlink/copy'
  // Free-space guard applied before an import writes to its destination
  minimumFreeSpaceWhenImporting?: number
  skipFreeSpaceCheckWhenImporting?: boolean
  // Show completed external downloads (torrents/NZBs) in the Activity view
  showCompletedExternalDownloads?: boolean
  // Number of days to retain activity history. A background job prunes entries
  // older than this window daily. Zero keeps history indefinitely.
  historyRetentionDays?: number

  // Maximum number of history entries read from a download client per poll, applied
  // client-side after the (unbounded) fetch. Matches Sonarr/Readarr's
  // DownloadClientHistoryLimit, default 60.
  downloadClientHistoryLimit?: number
  // Failed download handling
  failedDownloadHandlingEnabled?: boolean
  failedDownloadAutoSearch?: boolean
  // Hours a torrent may go without any download progress before it is handled as a failed
  // download. 0 turns it off; the server accepts 0-720. Only read while failed download
  // handling is on.
  stalledDownloadTimeoutHours?: number
  // Optional admin credentials used when saving settings to create/update an initial admin user
  adminUsername?: string
  adminPassword?: string

  // Notification settings
  webhookUrl?: string
  enabledNotificationTriggers?: string[]
  // New webhook format (multiple webhooks)
  webhooks?: Array<{
    id: string
    name: string
    url: string
    type: 'Pushbullet' | 'Telegram' | 'Slack' | 'Discord' | 'Pushover' | 'NTFY' | 'Zapier'
    triggers: string[]
    isEnabled: boolean
  }>

  // Configured custom scripts. Each entry is one executable Listenarr runs on the
  // channels it is enabled for. See CustomScriptConfiguration.cs.
  customScripts?: CustomScriptConfiguration[]

  // Configured email notification targets. Each entry is one SMTP server Listenarr sends through
  // on the channels it is enabled for. See EmailConfiguration.cs.
  emails?: EmailConfiguration[]

  // Discord bot integration settings (optional)
  discordBotEnabled?: boolean
  discordApplicationId?: string
  discordGuildId?: string
  // Optional Discord channel id to restrict commands to a single channel
  discordChannelId?: string
  // Stored token (if provided via Settings). Note security implications.
  discordBotToken?: string
  // Command group and subcommand names, resulting in `/group subcommand` usage
  discordCommandGroupName?: string
  discordCommandSubcommandName?: string
  // Optional bot appearance customization
  discordBotUsername?: string
  discordBotAvatar?: string

  // Search behavior settings
  // Enable OpenLibrary augmentation/search
  enableOpenLibrarySearch?: boolean
  // Enable direct ASIN (Amazon identifier) lookups during intelligent searches
  enableAmazonSearch?: boolean
  // Enable the Audible-first lookup attempt during intelligent searches
  enableAudibleSearch?: boolean
  defaultSearchRegion?: string
  defaultSearchLanguage?: string

  // Scheduled provider-metadata refresh
  metadataRefreshEnabled?: boolean
  metadataRefreshIntervalHours?: number
  metadataRefreshStaleAfterDays?: number
  metadataRefreshRequestsPerHour?: number
  metadataRefreshMinimumSpacingMs?: number

  // Housekeeping: the daily sweep that removes finished job records and stale cache rows.
  // 0 keeps every record and disables the sweep. Ships with dry run on, so an upgraded
  // install reports what it would remove before it deletes anything.
  housekeepingRetentionDays?: number
  housekeepingDryRun?: boolean

  // Scheduled repair of stored author identities. Enabled and dryRun are two switches with
  // three meaningful states between them: off, preview (looks up and writes nothing) and
  // repair (looks up and rewrites the stored records).
  authorIdentityRepairEnabled?: boolean
  authorIdentityRepairDryRun?: boolean
  authorIdentityRepairIntervalHours?: number
  authorIdentityRepairMaxRowsPerRun?: number
  authorIdentityRepairRecheckAfterDays?: number

  // Opt-in content-type gate: reject releases that are clearly music (default off)
  rejectClearlyMusicReleases?: boolean
}

export interface ProwlarrImportConnectionSettings {
  url: string
  port?: number
  tagFilter?: string
  hasSavedApiKey: boolean
}

export interface NamingPatternPreview {
  folderExample: string
  singleFileExample: string
  multiFileExamples: string[]
  multiFileAmbiguous: boolean
}

export interface StartupConfig {
  logLevel?: string
  enableSsl?: boolean
  port?: number
  sslPort?: number
  urlBase?: string
  applicationUrl?: string
  bindAddress?: string
  apiKey?: string
  authenticationMethod?: string
  updateMechanism?: string
  launchBrowser?: boolean
  branch?: string
  instanceName?: string
  syslogPort?: number
  analyticsEnabled?: boolean
  authenticationRequired?: string | boolean
  // PascalCase variant is accepted for compatibility with some server responses
  AuthenticationRequired?: string | boolean
  apiVersion?: string | number
  ApiVersion?: string | number
  sslCertPath?: string
  sslCertPassword?: string
}

export interface StartupConfigDto {
  authenticationRequired?: string | boolean
  AuthenticationRequired?: string | boolean
  apiVersion?: string | number
  ApiVersion?: string | number
}

export interface AudibleBookMetadata {
  title: string
  subtitle?: string
  authors: string[]
  publishedDate?: string
  publishYear?: string
  series?: string
  seriesNumber?: string
  seriesAsin?: string
  seriesMemberships?: AudiobookSeriesMembership[]
  seriesList?: string[]
  description?: string
  genres?: string[]
  tags?: string[]
  narrators?: string[]
  isbn?: string
  asin: string
  searchResult?: SearchResult
  publisher?: string
  language?: string
  runtime?: number
  edition?: string
  version?: string
  imageUrl?: string
  explicit?: boolean
  abridged?: boolean
  source?: string
  sourceLink?: string
  region?: string
  openLibraryId?: string
  metadataSource?: string
  // Optional local mapping to a quality profile ID when viewing in the UI
  qualityProfileId?: number
}

export interface AuthorCatalogBook {
  asin?: string
  title: string
  subtitle?: string
  authors?: string[]
  imageUrl?: string
  runtime?: number
  language?: string
  publisher?: string
  narrators?: string[]
  genres?: string[]
  series?: string
  seriesNumber?: string
  publishedDate?: string
  isbn?: string
  link?: string
  metadataSource?: string
}

export interface AuthorCatalogResponse {
  author: {
    asin?: string
    name: string
    image?: string
  }
  books: AuthorCatalogBook[]
  totalBooks: number
}

export interface RelatedAuthorItem {
  asin?: string
  name: string
}

export interface AuthorLookupResponse {
  asin?: string
  name: string
  image?: string
  cachedPath?: string
  description?: string
  similarAuthors?: RelatedAuthorItem[]
}

export interface SeriesCatalogBook {
  asin?: string
  title: string
  subtitle?: string
  authors?: string[]
  imageUrl?: string
  runtime?: number
  language?: string
  publisher?: string
  narrators?: string[]
  genres?: string[]
  series?: string
  seriesNumber?: string
  publishedDate?: string
  isbn?: string
  link?: string
  metadataSource?: string
}

export interface SeriesCatalogResponse {
  series: {
    asin?: string
    name: string
    image?: string
    description?: string
  }
  books: SeriesCatalogBook[]
  totalBooks: number
}

export interface SeriesLookupResponse {
  asin?: string
  name: string
  image?: string
  cachedPath?: string
  description?: string
  totalBooks?: number
}

export interface MonitoredAuthor {
  id: number
  authorName: string
  authorAsin?: string
  region: string
  language: string
  qualityProfileId?: number | null
  createdAt: string
  updatedAt: string
  lastCheckedAt?: string
  lastSuccessfulSyncAt?: string
  lastError?: string
}

export interface AuthorMonitoringStatusResponse {
  isMonitored: boolean
  monitoredAuthor?: MonitoredAuthor | null
}

export interface MonitorAuthorResponse {
  message: string
  monitoredAuthor: MonitoredAuthor
  addedCount: number
  existingCount: number
  failedCount: number
  errorMessage?: string
}

export interface MonitoredSeries {
  id: number
  seriesName: string
  seriesAsin?: string
  region: string
  language: string
  qualityProfileId?: number | null
  createdAt: string
  updatedAt: string
  lastCheckedAt?: string
  lastSuccessfulSyncAt?: string
  lastError?: string
}

export interface SeriesMonitoringStatusResponse {
  isMonitored: boolean
  monitoredSeries?: MonitoredSeries | null
}

export interface MonitorSeriesResponse {
  message: string
  monitoredSeries: MonitoredSeries
  addedCount: number
  existingCount: number
  failedCount: number
  errorMessage?: string
}

export type AudiobookExternalIdentifierType = 'Asin' | 'Isbn' | 'OpenLibraryId'
export type AudiobookExternalIdentifierSource = 'Provider' | 'Imported' | 'Manual'

export interface AudiobookSeriesMembership {
  id?: number
  seriesName: string
  seriesNumber?: string
  seriesAsin?: string
  isPrimary?: boolean
  sortOrder?: number
}

export interface AudiobookExternalIdentifier {
  id: number
  type: AudiobookExternalIdentifierType
  value: string
  valueNormalized: string
  region?: string | null
  isPrimary: boolean
  source: AudiobookExternalIdentifierSource
  createdAt?: string
  updatedAt?: string
}

export interface AudiobookExternalIdentifierInput {
  type: AudiobookExternalIdentifierType
  value: string
  region?: string | null
  isPrimary?: boolean
  source?: AudiobookExternalIdentifierSource
}

export type AudiobookStatus = 'downloading' | 'no-file' | 'quality-mismatch' | 'quality-match'

export interface Audiobook {
  id: number
  title: string
  subtitle?: string
  authors?: string[]
  publishedDate?: string
  publishYear?: string
  added?: string | null
  series?: string
  seriesNumber?: string
  seriesMemberships?: AudiobookSeriesMembership[]
  description?: string
  genres?: string[]
  tags?: string[]
  narrators?: string[]
  isbn?: string
  asin?: string
  // Server-computed in the library list: why Audible can't be asked for this book (missing_title,
  // missing_author, missing_asin, invalid_asin, missing_region); the "Broken books" group lists the
  // books that have some
  brokenReasons?: string[]
  openLibraryId?: string
  publisher?: string
  language?: string
  runtime?: number
  edition?: string
  version?: string
  imageUrl?: string
  explicit?: boolean
  abridged?: boolean
  monitored?: boolean
  filePath?: string
  fileSize?: number
  fileCount?: number
  basePath?: string
  files?: {
    id: number
    path?: string
    size?: number
    durationSeconds?: number
    format?: string
    container?: string
    codec?: string
    bitrate?: number
    sampleRate?: number
    channels?: number
    createdAt?: string
    source?: string
  }[]
  quality?: string
  qualityProfileId?: number
  // Optional list of author ASINs (populated by backend when available)
  authorAsins?: string[]
  identifiers?: AudiobookExternalIdentifier[]
  // The library's list: the region of asin, when the book's identifiers say it
  asinRegion?: string | null
  // Server-computed flag indicating if this audiobook is wanted (monitored and missing files)
  wanted?: boolean
  // Server-computed list status used by slim /library responses.
  status?: AudiobookStatus
}

export interface AudiobookUpdateRequest {
  title?: string
  subtitle?: string
  authors?: string[]
  imageUrl?: string
  publishYear?: string
  publishedDate?: string
  series?: string
  seriesNumber?: string
  seriesMemberships?: AudiobookSeriesMembership[]
  description?: string
  genres?: string[]
  tags?: string[]
  narrators?: string[]
  isbn?: string[]
  asin?: string
  openLibraryId?: string
  publisher?: string
  language?: string
  runtime?: number
  edition?: string
  version?: string
  explicit?: boolean
  abridged?: boolean
  monitored?: boolean
  filePath?: string
  fileSize?: number
  basePath?: string
  quality?: string
  qualityProfileId?: number
}

/**
 * Stable operational outcome, matching HistoryOutcome on the server. Sent as the name
 * rather than the ordinal because the endpoint binds the enum by name.
 */
export type HistoryOutcome = 'Requested' | 'Succeeded' | 'Failed' | 'Skipped' | 'Retrying'

export const HISTORY_OUTCOMES: readonly HistoryOutcome[] = [
  'Requested',
  'Succeeded',
  'Failed',
  'Skipped',
  'Retrying',
]

export type DownloadProtocolName = 'Unknown' | 'Torrent' | 'Usenet'

/** Every field on the server's History entity. */
export interface History {
  id: number
  audiobookId?: number
  audiobookExternalId?: string
  audiobookTitle?: string
  /** The release or file the action was about. */
  sourceTitle?: string
  eventType: string
  message?: string
  /** Pipeline stage, or the download client's name for download events. */
  source?: string
  timestamp: string
  notificationSent?: boolean
  data?: string
  outcome?: HistoryOutcome
  downloadId?: string
  downloadClientId?: string
  /** Groups the attempts that belong to one workflow. */
  correlationId?: string
  idempotencyKey?: string
  parentEventId?: number
  /** Failure detail, kept separately from the display message. */
  error?: string
  protocol?: DownloadProtocolName | number
  indexer?: string
  quality?: string
  size?: number
}

/** One page of history, with the total of the whole filtered set rather than of the page. */
export interface HistoryPage {
  history: History[]
  total: number
  limit: number
  offset: number
}

/** One entry with every other attempt sharing its correlation id, oldest first. */
export interface HistoryDetails {
  entry: History
  related: History[]
}

export type HistorySortKey = 'timestamp' | 'eventType' | 'outcome' | 'source'

/**
 * Everything GET /history accepts. An options object rather than positional arguments
 * because twelve parameters is not callable any other way.
 */
export interface HistoryQueryParams {
  limit?: number
  offset?: number
  sortBy?: HistorySortKey
  sortDirection?: 'asc' | 'desc'
  /** One event type, or several as a comma-separated list. */
  eventType?: string
  outcome?: HistoryOutcome
  /** Inclusive ISO-8601 lower bound. */
  from?: string
  /** Inclusive ISO-8601 upper bound. */
  to?: string
  audiobookId?: number
  downloadId?: string
  downloadClientId?: string
  correlationId?: string
}

/**
 * One release that failed for one book and will not be grabbed for that book again, as the
 * backend's BlockedRelease domain model stores it. Scoped to the book: there is no navigation
 * property to the audiobook, so the book's own title is resolved on the frontend the same way
 * ActivityView resolves a queue item's title, not carried on this object.
 */
export interface BlockedRelease {
  id: number
  audiobookId: number
  releaseIdentifier: string
  title: string
  size?: number | null
  blockedAt: string
  reason: string
}

export interface Indexer {
  id: number
  name: string
  type: string // "Torrent" or "Usenet"
  implementation: string // "Newznab", "Torznab", "Custom"
  url: string
  apiKey?: string
  categories?: string
  animeCategories?: string
  enableRss: boolean
  enableAutomaticSearch: boolean
  enableInteractiveSearch: boolean
  enableAnimeStandardSearch: boolean
  isEnabled: boolean
  priority: number
  // Download client this indexer's grabs go to, or null/absent for any client of the
  // right protocol. Matches Readarr's per-indexer Download Client setting.
  downloadClientId?: string | null
  minimumAge: number
  retention: number
  maximumSize: number
  additionalSettings?: string
  seedRatio?: number | null // Torrent only. Unset leaves the download client's own ratio alone.
  seedTime?: number | null // Minutes. Torrent only. Unset leaves the client's own seeding time alone.
  createdAt: string
  updatedAt: string
  lastTestedAt?: string
  lastTestSuccessful?: boolean
  lastTestError?: string
}

export interface SystemReadiness {
  isReady: boolean
  status: string
  databaseConnected: boolean
  migrationsCurrent: boolean
  errorCode?: string | null
  filesystemReady: boolean
  filesystemStatus: 'Pending' | 'Running' | 'Ready' | 'Failed'
  filesystemPhase?: string | null
  filesystemErrorCode?: string | null
  filesystemErrorMessage?: string | null
}

export interface SystemInfo {
  version: string
  operatingSystem: string
  runtime: string
  uptime: string
  memory: MemoryInfo
  cpu: CpuInfo
  startTime: string
}

export interface MemoryInfo {
  usedBytes: number
  totalBytes: number
  freeBytes: number
  usedPercentage: number
  usedFormatted: string
  totalFormatted: string
  freeFormatted: string
}

export interface CpuInfo {
  usagePercentage: number
  processorCount: number
}

export interface StorageInfo {
  usedBytes: number
  totalBytes: number
  freeBytes: number
  usedPercentage: number
  usedFormatted: string
  totalFormatted: string
  freeFormatted: string
  driveName: string
  status: string
  disks: DiskStorageInfo[]
}

export interface DiskStorageInfo {
  label: string
  path: string
  usedBytes: number
  totalBytes: number
  freeBytes: number
  usedPercentage: number
  usedFormatted: string
  totalFormatted: string
  freeFormatted: string
  status: string
}

export interface ServiceHealth {
  status: string // "healthy", "warning", "error", "unknown"
  version: string
  uptime: string
  downloadClients: DownloadClientHealth
  externalApis: ExternalApiHealth
  /** Absent from a backend that predates indexer health checks. */
  indexers?: IndexerHealth
}

export interface IndexerHealth {
  status: string // "healthy", "warning", "error", "unknown"
  /** Enabled indexers the request gate would send a search to right now. */
  available: number
  /** Enabled indexers. */
  total: number
  checks: IndexerHealthCheck[]
  /** The enabled indexers in a request cooldown. Absent from a backend that predates it. */
  cooldowns?: IndexerCooldownHealth[]
}

export interface IndexerHealthCheck {
  /** "IndexerStatus": enabled indexers the request gate is holding back. */
  kind: string
  status: string // "warning", "error"
  message: string
  indexerNames: string[]
}

export interface IndexerCooldownHealth {
  indexerId: number
  name: string
  /** UTC; the earliest time a request may be sent again. */
  untilUtc: string
  /** The deferral reason's name, eg. RateLimited or FailureLadder. */
  reason: string
}

export interface DownloadClientHealth {
  status: string
  connected: number
  total: number
  clients: ClientStatus[]
}

export interface ExternalApiHealth {
  status: string
  connected: number
  total: number
  apis: ApiStatus[]
}

export interface ClientStatus {
  name: string
  status: string // "connected", "disconnected", "unknown"
  type?: string
  /** Why status is not "connected" (e.g. "timeout", "error"). Null when connected or unknown. */
  failureReason?: string | null
}

export interface ApiStatus {
  name: string
  status: string // "connected", "disconnected", "unknown"
  enabled: boolean
}

// One periodic worker as GET /system/tasks reports it.
export interface ScheduledTask {
  name: string
  displayName: string
  /**
   * The gap between cycles in whole seconds, or null when the worker's interval cannot be
   * stated in that unit. Nullable and not optional: the server always sends the key, and
   * null is a value rather than an absence. Test for null on purpose, because null and 0
   * are indistinguishable here under `> 0`, `??` and arithmetic, and a real 0 means a
   * worker that declared a zero interval.
   */
  intervalSeconds: number | null
  /** Why intervalSeconds is null, on the rows where it is, and absent on the rest. */
  intervalError?: string
  registeredAt: string // ISO date string
  /** False once the worker's loop has ended. The row stays so the failure stays visible. */
  isRegistered: boolean
  isRunning: boolean
  /** Whether POST to this task's run route will be accepted, so a button can say so first. */
  isManualRunAllowed: boolean
  lastStartedAt?: string // ISO date string
  lastEndedAt?: string // ISO date string
  lastDurationSeconds?: number
  lastOutcome: string // "Unknown", "Succeeded", "Failed", "Canceled"
  lastTrigger?: string // "Scheduled", "Manual"
  nextExecution?: string // ISO date string
}

// The answer to POST /system/tasks/{name}/run. Both outcomes are 202 with an otherwise
// identical row, so `triggered` is the only thing that tells them apart.
export interface ScheduledTaskRun {
  triggered: 'started' | 'already-running'
  task: ScheduledTask
}

export interface LogEntry {
  id: string
  timestamp: string // ISO date string
  level: string // "Info", "Warning", "Error", "Debug"
  message: string
  exception?: string
  source?: string
}

export interface QualityProfile {
  id?: number
  name: string
  description?: string
  qualities: QualityDefinition[]
  // Whether an acquired audiobook may be replaced by a better release. Absent on responses from
  // an older server, where a blank cutoffQuality carried the same meaning.
  upgradeAllowed?: boolean
  cutoffQuality?: string
  minimumSize?: number // MB (optional - no minimum if not set)
  maximumSize?: number // MB (optional - no maximum if not set)
  preferredFormats?: string[] // e.g., ["m4b", "mp3", "m4a", "flac", "opus"]
  preferredWords?: string[] // Words that increase score
  mustNotContain?: string[] // Instant rejection
  mustContain?: string[] // Must be present
  preferredLanguages?: string[] // e.g., ["English", "Spanish"]
  minimumSeeders?: number
  minimumScore?: number // Minimum score threshold for automatic downloads
  isDefault?: boolean
  preferNewerReleases?: boolean
  maximumAge?: number // days (0 = no limit)
  preferredReleaseShape?: ReleaseShapePreference
  customGroupNames?: Record<string, string> // Custom names for quality groups by codec
  createdAt?: string
  updatedAt?: string
}

/**
 * How a profile treats a bundle or omnibus release against a single-book one. Scored, not
 * filtered: a release on the wrong side of the preference is penalised and still eligible.
 * Serialized by name, matching ReleaseShapePreference's JsonStringEnumMemberName values.
 */
export type ReleaseShapePreference = 'none' | 'individual' | 'bundle'

export interface QualityDefinition {
  quality: string // e.g., "320kbps", "192kbps", "lossless"
  allowed: boolean
  priority: number // Lower = higher priority
  codec?: string
  bitrate?: number
  isLossless?: boolean
}

/**
 * Extended quality information for better organization
 * Maps the string identifiers to structured codec/bitrate data
 */
export interface QualityInfo {
  id: string // Unique identifier matching QualityDefinition.quality
  label: string // Display label (e.g., "MP3 320 kbps")
  codec: string // Codec type (MP3, AAC, M4B, OPUS, OGG Vorbis, FLAC)
  bitrate?: number // Bitrate in kbps (optional for lossless)
  isLossless: boolean // Whether codec is lossless
  category: 'lossy' | 'lossless' | 'unknown' // Category for grouping
}

/**
 * Quality group for organizing qualities by category
 */
export interface QualityGroup {
  category: 'lossy' | 'lossless' | 'unknown'
  label: string
  qualities: QualityInfo[]
}

/**
 * Codec definition - represents a codec family (MP3, AAC, FLAC, etc.)
 */
export interface CodecDefinition {
  codec: string // Codec identifier (MP3, AAC, FLAC, etc.)
  label: string // Display label
  isLossless: boolean
  bitrates?: number[] // Available bitrates for lossy codecs
  supportsVBR?: boolean // Whether codec supports variable bitrate
}

/**
 * Quality item for the drag-and-drop UI
 */
export interface QualityItem {
  id: string // Full quality ID (e.g., "MP3 320kbps")
  codec: string // Codec name
  bitrate?: number // Bitrate in kbps
  label: string // Display label
  isLossless: boolean
  enabled: boolean // Whether quality is selected
  priority: number // Position in list (lower = higher priority)
}

export interface QualityScore {
  searchResult: SearchResult
  totalScore: number
  scoreBreakdown: Record<string, number>
  rejectionReasons: string[]
  isRejected: boolean
  // Optional Prowlarr-style composite smart score and breakdown
  smartScore?: number
  smartScoreBreakdown?: Record<string, number>
}

export type SearchSortBy =
  | 'Seeders'
  | 'Leechers'
  | 'Size'
  | 'PublishedDate'
  | 'Title'
  | 'Source'
  | 'Language'
  | 'Quality'
  | 'Grabs'
  | 'Score'

export type SearchSortDirection = 'Ascending' | 'Descending'

// Manual import types (correspond to server ManualImport DTOs)
export interface ManualImportPreviewItem {
  relativePath: string
  fullPath: string
  size: string
  series?: string | null
  season?: string | null
  episodes?: string | null
  quality?: string | null
  languages: string[]
  releaseType?: string
}

export interface ManualImportPreviewResponse {
  items: ManualImportPreviewItem[]
}

export interface ManualImportRequestItem {
  relativePath?: string
  fullPath: string
  matchedAudiobookId?: number
  expectedBasePath?: string
  releaseGroup?: string | null
  qualityProfileId?: number | null
  language?: string | null
  size?: string | null
}

export interface ManualImportRequest {
  path: string
  mode?: 'automatic' | 'interactive'
  action?: 'none' | 'move' | 'copy' | 'hardlink/copy'
  includeCompanionFiles?: boolean
  cleanupEmptySourceFolders?: boolean
  items?: ManualImportRequestItem[]
}

export interface ManualImportResult {
  success: boolean
  sourcePath?: string
  destinationPath?: string
  audiobook?: Audiobook
  error?: string
  skipped?: boolean
  skipReason?: string
  requestedAction?: string
  effectiveAction?: string
  sourceDisposition?: string
  warningCode?: string
  warning?: string
}

// Audible API Types
export interface AudibleBookResponse {
  asin?: string
  title?: string
  subtitle?: string
  authors?: AudibleAuthor[]
  narrators?: AudibleNarrator[]
  publisher?: string
  publishDate?: string
  description?: string
  imageUrl?: string
  lengthMinutes?: number
  runtime?: number
  language?: string
  genres?: AudibleGenre[]
  series?: AudibleSeries[]
  explicit?: boolean
  releaseDate?: string
  isbn?: string
  region?: string
  bookFormat?: string
}

export interface AudibleAuthor {
  asin?: string
  name?: string
  region?: string
}

export interface AudibleNarrator {
  name?: string
}

export interface AudibleGenre {
  asin?: string
  name?: string
  type?: string
}

export interface AudibleSeries {
  asin?: string
  name?: string
  position?: string
}

export interface AudibleSearchResponse {
  results?: AudibleSearchResult[]
  totalResults?: number
}

export interface AudibleSearchResult {
  asin?: string
  title?: string
  authors?: AudibleAuthor[]
  imageUrl?: string
  lengthMinutes?: number
  language?: string
  series?: AudibleSeries[]
  publisher?: string
  narrators?: AudibleNarrator[]
  releaseDate?: string
  link?: string
}

/**
 * Response wrapper for search operations that can contain different types of results
 */
export interface SearchResponse {
  indexerResults: IndexerSearchResult[]
  metadataResults: MetadataSearchResult[]
  totalCount: number
}

// Unmatched file scan types

export interface UnmatchedFileItem {
  fullPath: string
  sourceFiles?: string[]
  relativePath: string
  bookFolder: string
  size: number
  fileCount: number
  durationSeconds?: number | null
  title?: string
  author?: string
  series?: string
  seriesNumber?: string
  year?: string
  narrator?: string
  narrators?: string[]
  description?: string
  coverPath?: string
  asin?: string
  format: string
  duration?: string
}

export interface UnmatchedFilesResponse {
  jobId: string
  status: 'Queued' | 'Processing' | 'Completed' | 'Failed'
  error?: string
  warnings?: string[]
  items: UnmatchedFileItem[]
}

export interface SavedUnmatchedResponse {
  lastScannedAt?: string
  warnings?: string[]
  items: UnmatchedFileItem[]
}

export interface BulkRenameRequest {
  audiobookIds: number[]
}

export interface FileRenamePreview {
  fileId: number
  currentPath?: string
  newPath?: string
  currentFilename?: string
  newFilename?: string
  changed: boolean
}

export interface RenamePathSemanticsSnapshot {
  syntax: 'Windows' | 'Unix'
  caseSensitivity: 'Unknown' | 'Sensitive' | 'Insensitive'
  requestedMode: 'Auto' | 'Sensitive' | 'Insensitive'
  boundaryPath: string
}

export interface RenamePreview {
  audiobookId: number
  audiobookTitle?: string
  currentFolderPath?: string
  currentFolderSemantics?: RenamePathSemanticsSnapshot
  newFolderPath?: string
  folderChanged: boolean
  fileRenames: FileRenamePreview[]
  hasChanges: boolean
}

export interface FileRenameOperation {
  fileId: number
  currentPath: string
  newPath: string
}

export interface RenameOperation {
  audiobookId: number
  currentFolderPath?: string
  currentFolderSemantics?: RenamePathSemanticsSnapshot
  newFolderPath?: string
  fileRenames: FileRenameOperation[]
}

export interface ExecuteRenameRequest {
  operations: RenameOperation[]
}

export interface FileRenameResultItem {
  fileId: number
  previousPath?: string
  newPath?: string
  success: boolean
  rolledBack: boolean
  sourceRetained?: boolean
  error?: string
}

export interface RenameResult {
  audiobookId: number
  success: boolean
  conflict: boolean
  error?: string
  renamedFiles: FileRenameResultItem[]
}

/** Why a backup archive was produced. Mirrors the backend BackupTrigger enum. */
export type BackupTrigger = 'Manual' | 'Migration'

/**
 * One backup archive on disk. Carries no path: an archive holds the database and config.json,
 * so the API never says where it is or hands out its bytes.
 */
export interface BackupArchive {
  name: string
  trigger: BackupTrigger
  sizeBytes: number
  createdAtUtc: string
}
