using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ArcademiaGameLauncher.Models;
using Microsoft.Extensions.Logging;

namespace ArcademiaGameLauncher.Services
{
    public interface IApiClient
    {
        HttpClient Http { get; }

        Task UploadGameLogsAsync(
            string token,
            Stream archive,
            CancellationToken cancellationToken,
            string contentType = "application/zip"
        );

        Task<ControllerMapping> GetControllerMappingAsync(CancellationToken cancellationToken);
        Task<Stream> GetSiteLogoAsync(CancellationToken cancellationToken);
        Task<string> GetLatestUpdaterVersionAsync(
            string installedVersion,
            ILogger<UpdaterService> _logger
        );
        Task<Stream> GetUpdaterDownloadAsync(
            string versionNumber,
            CancellationToken cancellationToken
        );
        Task<bool> UpdateRemoteUpdaterVersionAsync(
            string newVersion,
            ILogger<UpdaterService> _logger
        );
        Task<IEnumerable<GameInfo>> GetMachineGamesAsync(
            ILogger<UpdaterService> _logger,
            CancellationToken cancellationToken
        );
        Task<IEnumerable<CollectionInfo>> GetMachineCollectionsAsync(
            ILogger<UpdaterService> _logger,
            CancellationToken cancellationToken
        );
        Task<(Stream Stream, long? ContentLength)> GetGameDownloadAsync(
            int gameId,
            string versionNumber,
            ILogger<UpdaterService> _logger,
            CancellationToken cancellationToken
        );
        Task<bool> UpdateRemoteGameVersionAsync(
            int gameId,
            string newVersion,
            ILogger<UpdaterService> _logger
        );

        Task<byte[]> GetGameThumbnailBytesAsync(int gameId, CancellationToken cancellationToken);

        Task<ScorePostResult> PostLeaderboardScoreAsync(
            SessionQueueItem item,
            CancellationToken cancellationToken
        );

        Task<ClaimPostResult> CreateClaimAsync(
            string targetScoreId,
            string sessionId,
            string apiKey,
            CancellationToken cancellationToken
        );

        Task CancelClaimAsync(string code, CancellationToken cancellationToken);

        Task<ClaimStatusResult> GetClaimStatusAsync(string code, CancellationToken cancellationToken);

        Task<ScoreNameResult> SetScorePlayerNameAsync(
            string scoreId,
            string sessionId,
            string apiKey,
            string playerName,
            CancellationToken cancellationToken
        );

        Task<ScoreReadResult> ReadLeaderboardScoresAsync(
            ScoreReadRequest request,
            string sessionId,
            CancellationToken cancellationToken
        );

        Task<ScoreReadResult> GetAchievementGameAsync(
            int gameId,
            string sessionId,
            CancellationToken cancellationToken
        );

        Task<AchievementUnlockResult> PostAchievementUnlockAsync(
            SessionQueueItem item,
            CancellationToken cancellationToken
        );

        Task<SessionClaimRegisterResult> RegisterSessionClaimAsync(
            string sessionId,
            string codeHash,
            string shownAtUtc,
            long? shownAgoMs,
            CancellationToken cancellationToken
        );

        Task<SessionClaimRegisterResult> GetSessionClaimStatusAsync(
            string codeHash,
            CancellationToken cancellationToken
        );

        Task CancelSessionClaimAsync(string codeHash, CancellationToken cancellationToken);

        Task<byte[]> GetBytesAsync(string url, CancellationToken cancellationToken);
    }

    public class ApiClient(HttpClient http) : IApiClient
    {
        private readonly HttpClient _http = http;
        public HttpClient Http => _http;

        public async Task UploadGameLogsAsync(
            string token,
            Stream archive,
            CancellationToken cancellationToken,
            string contentType = "application/zip"
        )
        {
            var url =
                $"/api/GameLogs/Machine/Upload/{Uri.EscapeDataString(token)}"
                + (archive == null ? "?empty=true" : "");

            using HttpContent content =
                archive == null ? new ByteArrayContent([]) : new StreamContent(archive);
            content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(
                contentType
            );

            using var response = await _http.PostAsync(url, content, cancellationToken);
            if (!response.IsSuccessStatusCode)
                throw new HttpRequestException(
                    $"Game log upload failed: {(int)response.StatusCode} {response.ReasonPhrase}"
                );
        }

        public async Task<ControllerMapping> GetControllerMappingAsync(
            CancellationToken cancellationToken
        )
        {
            var response = await _http.GetAsync("/api/Assets/ControllerMapping", cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                var error = await response.Content.ReadAsStringAsync(cancellationToken);
                throw new Exception(
                    $"Failed to download controller mapping: {response.StatusCode} - {error}"
                );
            }
            return await response.Content.ReadFromJsonAsync<ControllerMapping>(cancellationToken);
        }

        public async Task<Stream> GetSiteLogoAsync(CancellationToken cancellationToken)
        {
            var response = await _http.GetAsync("/api/Assets/Logo", cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                var error = await response.Content.ReadAsStringAsync(cancellationToken);
                throw new Exception(
                    $"Failed to download site logo: {response.StatusCode} - {error}"
                );
            }
            return await response.Content.ReadAsStreamAsync(cancellationToken);
        }

        public async Task<string> GetLatestUpdaterVersionAsync(
            string installedVersion,
            ILogger<UpdaterService> _logger
        )
        {
            var response = await _http.GetAsync(
                $"/api/UpdaterVersions/Latest?currentVersion={Uri.EscapeDataString(installedVersion)}"
            );

            if (!response.IsSuccessStatusCode)
            {
                var errorMessage = await response.Content.ReadAsStringAsync();

                if (
                    response.StatusCode == System.Net.HttpStatusCode.BadRequest
                    || response.StatusCode == System.Net.HttpStatusCode.NotFound
                )
                {
                    if (_logger.IsEnabled(LogLevel.Warning))
                        _logger.LogWarning(
                            "[ApiClient] Warning whilst executing GetLatestUpdaterVersionAsync: {message}",
                            errorMessage
                        );
                }
                else if (_logger.IsEnabled(LogLevel.Error))
                    _logger.LogError(
                        "[ApiClient] Unexpected error whilst executing GetLatestUpdaterVersionAsync: {StatusCode}",
                        response.StatusCode
                    );

                throw new InvalidOperationException("Failed to retrieve UpdaterInfo.");
            }
            response.EnsureSuccessStatusCode();

            return await response.Content.ReadAsStringAsync();
        }

        public async Task<Stream> GetUpdaterDownloadAsync(
            string versionNumber,
            CancellationToken cancellationToken
        )
        {
            var response = await _http.GetAsync(
                $"/api/UpdaterVersions/Download?versionNumber={versionNumber}",
                cancellationToken
            );

            if (!response.IsSuccessStatusCode)
            {
                var error = await response.Content.ReadAsStringAsync(cancellationToken);
                throw new Exception($"Failed to download updater: {response.StatusCode} - {error}");
            }

            return await response.Content.ReadAsStreamAsync(cancellationToken);
        }

        public async Task<bool> UpdateRemoteUpdaterVersionAsync(
            string newVersion,
            ILogger<UpdaterService> _logger
        )
        {
            var content = new StringContent(
                JsonSerializer.Serialize(new { VersionNumber = newVersion }),
                System.Text.Encoding.UTF8,
                "application/json"
            );
            var response = await _http.PutAsync("/api/UpdaterVersions/UpdateVersion", content);

            if (!response.IsSuccessStatusCode)
            {
                var errorMessage = await response.Content.ReadAsStringAsync();

                if (
                    response.StatusCode == System.Net.HttpStatusCode.BadRequest
                    || response.StatusCode == System.Net.HttpStatusCode.NotFound
                )
                {
                    if (_logger.IsEnabled(LogLevel.Warning))
                        _logger.LogWarning(
                            "[ApiClient] Warning whilst executing UpdateRemoteUpdaterVersionAsync: {message}",
                            errorMessage
                        );
                }
                else if (_logger.IsEnabled(LogLevel.Error))
                    _logger.LogError(
                        "[ApiClient] Unexpected error whilst executing UpdateRemoteUpdaterVersionAsync: {StatusCode}",
                        response.StatusCode
                    );
            }
            response.EnsureSuccessStatusCode();

            return response.IsSuccessStatusCode;
        }

        public async Task<IEnumerable<GameInfo>> GetMachineGamesAsync(
            ILogger<UpdaterService> _logger,
            CancellationToken cancellationToken
        )
        {
            _logger.LogInformation("[ApiClient] Fetching machine games from API...");

            var response = await _http.GetAsync($"/api/MachineGames/Machine", cancellationToken);

            if (_logger.IsEnabled(LogLevel.Information))
                _logger.LogInformation(
                    "[ApiClient] Received response with status code: {StatusCode}",
                    response.StatusCode
                );

            if (!response.IsSuccessStatusCode)
            {
                var errorMessage = await response.Content.ReadAsStringAsync(cancellationToken);

                if (
                    response.StatusCode == System.Net.HttpStatusCode.BadRequest
                    || response.StatusCode == System.Net.HttpStatusCode.NotFound
                )
                {
                    if (_logger.IsEnabled(LogLevel.Warning))
                        _logger.LogWarning(
                            "[ApiClient] Warning whilst executing GetMachineGamesAsync: {message}",
                            errorMessage
                        );
                }
                else if (_logger.IsEnabled(LogLevel.Error))
                    _logger.LogError(
                        "[ApiClient] Unexpected error whilst executing GetMachineGamesAsync: {StatusCode}",
                        response.StatusCode
                    );

                _logger.LogInformation("[ApiClient] Returning empty game list due to error.");

                return [];
            }
            response.EnsureSuccessStatusCode();

            await using var stream = await response.Content.ReadAsStreamAsync();

            var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };

            var games = await JsonSerializer.DeserializeAsync<IEnumerable<GameInfo>>(
                stream,
                options
            );

            if (_logger.IsEnabled(LogLevel.Information))
                _logger.LogInformation(
                    "[ApiClient] Retrieved {GameCount} games from API.",
                    games?.Count() ?? 0
                );

            return games ?? [];
        }

        public async Task<IEnumerable<CollectionInfo>> GetMachineCollectionsAsync(
            ILogger<UpdaterService> _logger,
            CancellationToken cancellationToken
        )
        {
            _logger.LogInformation("[ApiClient] Fetching machine collections from API...");

            var response = await _http.GetAsync(
                $"/api/MachineGames/Machine/Collections",
                cancellationToken
            );

            if (_logger.IsEnabled(LogLevel.Information))
                _logger.LogInformation(
                    "[ApiClient] Received response with status code: {StatusCode}",
                    response.StatusCode
                );

            if (!response.IsSuccessStatusCode)
            {
                var errorMessage = await response.Content.ReadAsStringAsync(cancellationToken);

                if (
                    response.StatusCode == System.Net.HttpStatusCode.BadRequest
                    || response.StatusCode == System.Net.HttpStatusCode.NotFound
                )
                {
                    if (_logger.IsEnabled(LogLevel.Warning))
                        _logger.LogWarning(
                            "[ApiClient] Warning whilst executing GetMachineCollectionsAsync: {message}",
                            errorMessage
                        );
                }
                else if (_logger.IsEnabled(LogLevel.Error))
                    _logger.LogError(
                        "[ApiClient] Unexpected error whilst executing GetMachineCollectionsAsync: {StatusCode}",
                        response.StatusCode
                    );

                _logger.LogInformation("[ApiClient] Returning empty collection list due to error.");

                return [];
            }
            response.EnsureSuccessStatusCode();

            await using var stream = await response.Content.ReadAsStreamAsync();

            var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };

            var collections = await JsonSerializer.DeserializeAsync<IEnumerable<CollectionInfo>>(
                stream,
                options
            );

            if (_logger.IsEnabled(LogLevel.Information))
                _logger.LogInformation(
                    "[ApiClient] Retrieved {CollectionCount} collections from API.",
                    collections?.Count() ?? 0
                );

            return collections ?? [];
        }

        public async Task<(Stream Stream, long? ContentLength)> GetGameDownloadAsync(
            int gameId,
            string versionNumber,
            ILogger<UpdaterService> _logger,
            CancellationToken cancellationToken
        )
        {
            var response = await _http.GetAsync(
                $"/api/MachineGames/{gameId}/Download?versionNumber={versionNumber ?? "0.0.0"}",
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken
            );

            if (!response.IsSuccessStatusCode)
            {
                var error = await response.Content.ReadAsStringAsync(cancellationToken);
                throw new Exception($"Failed to download game: {response.StatusCode} - {error}");
            }

            return (
                await response.Content.ReadAsStreamAsync(cancellationToken),
                response.Content.Headers.ContentLength
            );
        }

        public async Task<bool> UpdateRemoteGameVersionAsync(
            int gameId,
            string newVersion,
            ILogger<UpdaterService> _logger
        )
        {
            var content = new StringContent(
                JsonSerializer.Serialize(new { VersionNumber = newVersion }),
                System.Text.Encoding.UTF8,
                "application/json"
            );
            var response = await _http.PutAsync(
                $"/api/MachineGames/{gameId}/UpdateVersion",
                content
            );

            if (!response.IsSuccessStatusCode)
            {
                var errorMessage = await response.Content.ReadAsStringAsync();

                if (
                    response.StatusCode == System.Net.HttpStatusCode.BadRequest
                    || response.StatusCode == System.Net.HttpStatusCode.NotFound
                )
                {
                    if (_logger.IsEnabled(LogLevel.Warning))
                        _logger.LogWarning(
                            "[ApiClient] Warning whilst executing UpdateRemoteGameVersionAsync: {message}",
                            errorMessage
                        );
                }
                else if (_logger.IsEnabled(LogLevel.Error))
                    _logger.LogError(
                        "[ApiClient] Unexpected error whilst executing UpdateRemoteGameVersionAsync: {StatusCode}",
                        response.StatusCode
                    );
            }
            response.EnsureSuccessStatusCode();

            return response.IsSuccessStatusCode;
        }

        public async Task<byte[]> GetGameThumbnailBytesAsync(
            int gameId,
            CancellationToken cancellationToken
        )
        {
            var response = await _http.GetAsync(
                $"/api/Games/{gameId}/Thumbnail",
                cancellationToken
            );
            if (!response.IsSuccessStatusCode)
                return null;
            byte[] bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken);
            return bytes.Length > 0 ? bytes : null;
        }

        public async Task<ScorePostResult> PostLeaderboardScoreAsync(
            SessionQueueItem item,
            CancellationToken cancellationToken
        )
        {
            JsonElement? metadata = null;
            if (!string.IsNullOrWhiteSpace(item.MetadataJson))
            {
                try
                {
                    using var doc = JsonDocument.Parse(item.MetadataJson);
                    metadata = doc.RootElement.Clone();
                }
                catch (JsonException) { }
            }

            var payload = new
            {
                scoreId = item.ScoreId,
                sessionId = item.ExternalId,
                apiKey = item.ApiKey,
                boardSlug = item.BoardSlug,
                value = item.ScoreValue,
                playerName = item.PlayerName,
                achievedAt = item.AchievedAtUtc,
                metadata,
            };

            try
            {
                using var response = await _http.PostAsJsonAsync(
                    "/api/Leaderboards/Machine/Scores",
                    payload,
                    cancellationToken
                );
                var body = await response.Content.ReadAsStringAsync(cancellationToken);

                if (response.IsSuccessStatusCode)
                {
                    using var doc = JsonDocument.Parse(body);
                    var root = doc.RootElement;
                    return new ScorePostResult(
                        ScorePostKind.Accepted,
                        root.TryGetProperty("scoreId", out var id) ? id.GetString() : item.ScoreId,
                        root.TryGetProperty("rank", out var rank) && rank.ValueKind == JsonValueKind.Number
                            ? rank.GetInt64()
                            : null,
                        root.TryGetProperty("duplicate", out var dup) && dup.ValueKind == JsonValueKind.True,
                        null
                    );
                }

                var status = (int)response.StatusCode;
                var message = string.IsNullOrWhiteSpace(body) ? response.ReasonPhrase : body;
                var transient = status is 401 or 408 or 429 || status >= 500;

                return new ScorePostResult(
                    transient ? ScorePostKind.Transient : ScorePostKind.Rejected,
                    item.ScoreId,
                    null,
                    false,
                    message
                );
            }
            catch (Exception ex)
                when (ex is HttpRequestException or TaskCanceledException or JsonException)
            {
                return new ScorePostResult(
                    ScorePostKind.Transient,
                    item.ScoreId,
                    null,
                    false,
                    ex.Message
                );
            }
        }

        public async Task<ClaimPostResult> CreateClaimAsync(
            string targetScoreId,
            string sessionId,
            string apiKey,
            CancellationToken cancellationToken
        )
        {
            var payload = new
            {
                targetScoreId,
                sessionId,
                apiKey,
            };

            try
            {
                using var response = await _http.PostAsJsonAsync(
                    "/api/Leaderboards/Machine/Claims",
                    payload,
                    cancellationToken
                );
                var body = await response.Content.ReadAsStringAsync(cancellationToken);

                if (response.IsSuccessStatusCode)
                {
                    using var doc = JsonDocument.Parse(body);
                    var root = doc.RootElement;
                    return new ClaimPostResult(
                        ClaimPostKind.Accepted,
                        root.GetProperty("claimUrl").GetString(),
                        root.GetProperty("expiresAt").GetDateTime().ToUniversalTime(),
                        null
                    );
                }

                var status = (int)response.StatusCode;
                var message = string.IsNullOrWhiteSpace(body) ? response.ReasonPhrase : body;
                var transient = status is 401 or 408 or 429 || status >= 500;

                return new ClaimPostResult(
                    transient ? ClaimPostKind.Transient : ClaimPostKind.Rejected,
                    null,
                    default,
                    message
                );
            }
            catch (Exception ex)
                when (ex is HttpRequestException or TaskCanceledException or JsonException)
            {
                return new ClaimPostResult(ClaimPostKind.Transient, null, default, ex.Message);
            }
        }

        public async Task CancelClaimAsync(string code, CancellationToken cancellationToken)
        {
            try
            {
                using var request = new HttpRequestMessage(
                    HttpMethod.Delete,
                    "/api/Leaderboards/Machine/Claims"
                )
                {
                    Content = JsonContent.Create(new { code }),
                };
                using var response = await _http.SendAsync(request, cancellationToken);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { }
        }

        public async Task<ClaimStatusResult> GetClaimStatusAsync(
            string code,
            CancellationToken cancellationToken
        )
        {
            try
            {
                using var response = await _http.PostAsJsonAsync(
                    "/api/Leaderboards/Machine/Claims/Status",
                    new { code },
                    cancellationToken
                );
                var body = await response.Content.ReadAsStringAsync(cancellationToken);

                if (response.IsSuccessStatusCode)
                {
                    using var doc = JsonDocument.Parse(body);
                    var root = doc.RootElement;
                    return new ClaimStatusResult(
                        ClaimPostKind.Accepted,
                        root.TryGetProperty("status", out var status) ? status.GetString() : null,
                        root.TryGetProperty("playerName", out var name) && name.ValueKind == JsonValueKind.String
                            ? name.GetString()
                            : null,
                        null
                    );
                }

                var statusCode = (int)response.StatusCode;
                var transient = statusCode is 401 or 408 or 429 || statusCode >= 500;
                return new ClaimStatusResult(
                    transient ? ClaimPostKind.Transient : ClaimPostKind.Rejected,
                    null,
                    null,
                    string.IsNullOrWhiteSpace(body) ? response.ReasonPhrase : body
                );
            }
            catch (Exception ex)
                when (ex is HttpRequestException or TaskCanceledException or JsonException)
            {
                return new ClaimStatusResult(ClaimPostKind.Transient, null, null, ex.Message);
            }
        }

        public async Task<ScoreNameResult> SetScorePlayerNameAsync(
            string scoreId,
            string sessionId,
            string apiKey,
            string playerName,
            CancellationToken cancellationToken
        )
        {
            var payload = new
            {
                scoreId,
                sessionId,
                apiKey,
                playerName,
            };

            try
            {
                using var response = await _http.PostAsJsonAsync(
                    "/api/Leaderboards/Machine/Scores/Name",
                    payload,
                    cancellationToken
                );
                var body = await response.Content.ReadAsStringAsync(cancellationToken);

                if (response.IsSuccessStatusCode)
                {
                    using var doc = JsonDocument.Parse(body);
                    var root = doc.RootElement;
                    return new ScoreNameResult(
                        ScorePostKind.Accepted,
                        root.TryGetProperty("playerName", out var name) ? name.GetString() : playerName,
                        null
                    );
                }

                var status = (int)response.StatusCode;
                var message = string.IsNullOrWhiteSpace(body) ? response.ReasonPhrase : body;
                var transient = status is 401 or 408 or 429 || status >= 500;

                return new ScoreNameResult(
                    transient ? ScorePostKind.Transient : ScorePostKind.Rejected,
                    null,
                    message
                );
            }
            catch (Exception ex)
                when (ex is HttpRequestException or TaskCanceledException or JsonException)
            {
                return new ScoreNameResult(ScorePostKind.Transient, null, ex.Message);
            }
        }

        private static string LocalTimeZoneId()
        {
            var local = TimeZoneInfo.Local;
            if (local.HasIanaId)
                return local.Id;
            return TimeZoneInfo.TryConvertWindowsIdToIanaId(local.Id, out var iana) ? iana : local.Id;
        }

        public async Task<ScoreReadResult> ReadLeaderboardScoresAsync(
            ScoreReadRequest request,
            string sessionId,
            CancellationToken cancellationToken
        )
        {
            var payload = new
            {
                sessionId,
                apiKey = request.ApiKey,
                boardSlug = request.BoardSlug,
                scope = request.Scope,
                mode = request.Mode,
                ranks = request.Ranks,
                scoreId = request.ScoreId,
                before = request.Before,
                after = request.After,
                timeZone = LocalTimeZoneId(),
                utcOffsetMinutes = (int)TimeZoneInfo.Local.GetUtcOffset(DateTime.UtcNow).TotalMinutes,
            };

            try
            {
                using var response = await _http.PostAsJsonAsync(
                    "/api/Leaderboards/Machine/Scores/Read",
                    payload,
                    cancellationToken
                );
                var body = await response.Content.ReadAsStringAsync(cancellationToken);

                if (response.IsSuccessStatusCode)
                {
                    using var doc = JsonDocument.Parse(body);
                    return new ScoreReadResult(ScorePostKind.Accepted, doc.RootElement.Clone(), null);
                }

                var status = (int)response.StatusCode;
                var message = string.IsNullOrWhiteSpace(body) ? response.ReasonPhrase : body;
                var transient = status is 401 or 408 or 429 || status >= 500;

                return new ScoreReadResult(
                    transient ? ScorePostKind.Transient : ScorePostKind.Rejected,
                    null,
                    message
                );
            }
            catch (Exception ex)
                when (ex is HttpRequestException or TaskCanceledException or JsonException)
            {
                return new ScoreReadResult(ScorePostKind.Transient, null, ex.Message);
            }
        }
        private static bool IsTransient(int status) => status is 401 or 408 or 429 || status >= 500;

        private static string ReadString(JsonElement root, string name) =>
            root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;

        public async Task<ScoreReadResult> GetAchievementGameAsync(
            int gameId,
            string sessionId,
            CancellationToken cancellationToken
        )
        {
            try
            {
                var url = $"/api/Achievements/Machine/Games/{gameId}"
                    + (string.IsNullOrEmpty(sessionId) ? "" : $"?sessionId={Uri.EscapeDataString(sessionId)}");
                using var response = await _http.GetAsync(url, cancellationToken);
                var body = await response.Content.ReadAsStringAsync(cancellationToken);

                if (response.IsSuccessStatusCode)
                {
                    using var doc = JsonDocument.Parse(body);
                    return new ScoreReadResult(ScorePostKind.Accepted, doc.RootElement.Clone(), null);
                }

                return new ScoreReadResult(
                    IsTransient((int)response.StatusCode) ? ScorePostKind.Transient : ScorePostKind.Rejected,
                    null,
                    string.IsNullOrWhiteSpace(body) ? response.ReasonPhrase : body
                );
            }
            catch (Exception ex)
                when (ex is HttpRequestException or TaskCanceledException or JsonException)
            {
                return new ScoreReadResult(ScorePostKind.Transient, null, ex.Message);
            }
        }

        public async Task<AchievementUnlockResult> PostAchievementUnlockAsync(
            SessionQueueItem item,
            CancellationToken cancellationToken
        )
        {
            var payload = new
            {
                unlockId = item.UnlockId,
                sessionId = item.ExternalId,
                apiKey = item.ApiKey,
                apiName = item.ApiName,
                achievedAt = item.AchievedAtUtc,
            };

            try
            {
                using var response = await _http.PostAsJsonAsync(
                    "/api/Achievements/Machine/Unlocks",
                    payload,
                    cancellationToken
                );
                var body = await response.Content.ReadAsStringAsync(cancellationToken);
                var status = (int)response.StatusCode;

                if (response.IsSuccessStatusCode)
                {
                    using var doc = JsonDocument.Parse(body);
                    var root = doc.RootElement;
                    return new AchievementUnlockResult(
                        AchievementPostKind.Accepted,
                        ReadString(root, "status"),
                        root.TryGetProperty("teamHadIt", out var had) && had.ValueKind == JsonValueKind.True,
                        ReadString(root, "teamLabel"),
                        ReadString(root, "teamClaimedBy"),
                        null,
                        ReadProgressUnlocked(root)
                    );
                }

                var message = string.IsNullOrWhiteSpace(body) ? response.ReasonPhrase : body;
                var kind =
                    IsTransient(status) ? AchievementPostKind.Transient
                    : status == 404 && message.Contains("API name", StringComparison.OrdinalIgnoreCase)
                        ? AchievementPostKind.Unknown
                    : AchievementPostKind.Rejected;
                return new AchievementUnlockResult(kind, null, false, null, null, message);
            }
            catch (Exception ex)
                when (ex is HttpRequestException or TaskCanceledException or JsonException)
            {
                return new AchievementUnlockResult(AchievementPostKind.Transient, null, false, null, null, ex.Message);
            }
        }

        private static List<string> ReadProgressUnlocked(JsonElement root)
        {
            var names = new List<string>();
            if (!root.TryGetProperty("progressUnlocked", out var list) || list.ValueKind != JsonValueKind.Array)
                return names;

            foreach (var item in list.EnumerateArray())
                if (item.ValueKind == JsonValueKind.Object && ReadString(item, "apiName") is string name)
                    names.Add(name);

            return names;
        }

        private async Task<SessionClaimRegisterResult> SendSessionClaimAsync(
            HttpMethod method,
            string path,
            object payload,
            CancellationToken cancellationToken
        )
        {
            try
            {
                using var request = new HttpRequestMessage(method, path) { Content = JsonContent.Create(payload) };
                using var response = await _http.SendAsync(request, cancellationToken);
                var body = await response.Content.ReadAsStringAsync(cancellationToken);

                if (response.IsSuccessStatusCode)
                {
                    using var doc = JsonDocument.Parse(body);
                    var root = doc.RootElement;
                    return new SessionClaimRegisterResult(
                        ClaimPostKind.Accepted,
                        ReadString(root, "status"),
                        ReadString(root, "claimedBy"),
                        null
                    );
                }

                return new SessionClaimRegisterResult(
                    IsTransient((int)response.StatusCode) ? ClaimPostKind.Transient : ClaimPostKind.Rejected,
                    null,
                    null,
                    string.IsNullOrWhiteSpace(body) ? response.ReasonPhrase : body
                );
            }
            catch (Exception ex)
                when (ex is HttpRequestException or TaskCanceledException or JsonException)
            {
                return new SessionClaimRegisterResult(ClaimPostKind.Transient, null, null, ex.Message);
            }
        }

        public Task<SessionClaimRegisterResult> RegisterSessionClaimAsync(
            string sessionId,
            string codeHash,
            string shownAtUtc,
            long? shownAgoMs,
            CancellationToken cancellationToken
        ) =>
            SendSessionClaimAsync(
                HttpMethod.Post,
                "/api/Achievements/Machine/Claims",
                new { sessionId, codeHash, shownAt = shownAtUtc, shownAgoMs },
                cancellationToken
            );

        public Task<SessionClaimRegisterResult> GetSessionClaimStatusAsync(
            string codeHash,
            CancellationToken cancellationToken
        ) =>
            SendSessionClaimAsync(
                HttpMethod.Post,
                "/api/Achievements/Machine/Claims/Status",
                new { codeHash },
                cancellationToken
            );

        public async Task CancelSessionClaimAsync(string codeHash, CancellationToken cancellationToken) =>
            await SendSessionClaimAsync(
                HttpMethod.Delete,
                "/api/Achievements/Machine/Claims",
                new { codeHash },
                cancellationToken
            );

        public async Task<byte[]> GetBytesAsync(string url, CancellationToken cancellationToken)
        {
            try
            {
                using var response = await _http.GetAsync(url, cancellationToken);
                if (!response.IsSuccessStatusCode)
                    return null;
                var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken);
                return bytes.Length > 0 ? bytes : null;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                return null;
            }
        }
    }
}
