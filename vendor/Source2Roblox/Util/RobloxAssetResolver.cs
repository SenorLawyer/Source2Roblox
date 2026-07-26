using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RobloxFiles;

namespace Source2Roblox.Util
{
    public sealed class RobloxAssetResolver
    {
        private const string AssetsUrl = "https://apis.roblox.com/assets/v1/assets";
        private const string OperationsUrl = "https://apis.roblox.com/assets/v1/operations";
        private const string UploadPrivacy = "openUse";
        private const int UploadIntervalMs = 510;
        private const long MaxRequestBytes = 20L * 1024 * 1024;
        private static readonly HttpClient Client = new HttpClient();
        private static readonly SemaphoreSlim UploadSlots = new SemaphoreSlim(8, 8);
        private static readonly object RateLock = new object();
        private static DateTime nextUploadStart = DateTime.MinValue;

        private readonly string rootDir;
        private readonly IRobloxAssetUploader uploader;
        private readonly bool requireUploadCredentials;
        private readonly RobloxAssetBindingSession bindingSession = new RobloxAssetBindingSession();

        public RobloxAssetResolver(string rootDir)
        {
            this.rootDir = rootDir;
            uploader = new DelegateUploader(UploadAsync);
            requireUploadCredentials = true;
        }

        internal RobloxAssetResolver(string rootDir, IRobloxAssetUploader uploader)
        {
            this.rootDir = rootDir;
            this.uploader = uploader ?? throw new ArgumentNullException(nameof(uploader));
        }

        public void BindTexture(string localPath, Instance target, string property)
        {
            Schedule(localPath, "Image", "image/png", ResolveProperty(target, property));
        }

        public void BindTexture(string localPath, Property targetProperty)
        {
            Schedule(localPath, "Image", "image/png", targetProperty);
        }

        public void BindMesh(string localPath, Instance target, string property)
        {
            Schedule(localPath, "Mesh", "model/x-file-mesh-data", ResolveProperty(target, property));
        }

        public void SaveVerified(RobloxFile file, string outputPath)
        {
            bindingSession.SaveVerified(file, outputPath);
        }

        private void Schedule(string localPath, string assetType, string contentType, Property targetProperty)
        {
            if (requireUploadCredentials)
                RequireUploadCredentials();

            if (targetProperty == null)
                throw new RobloxAssetBindingException(localPath, assetType, "binding",
                    new InvalidOperationException("The target property was not found."));

            string normalizedPath = NormalizeLocalPath(localPath);
            string filePath = Path.Combine(rootDir, normalizedPath.Replace('/', Path.DirectorySeparatorChar));
            Task<string> upload;

            if (!File.Exists(filePath))
                upload = Task.FromException<string>(new FileNotFoundException("Required upload file was not found.", filePath));
            else
                upload = uploader.UploadAsync(filePath, assetType, contentType);

            bindingSession.Schedule(normalizedPath, assetType, targetProperty, upload);
        }

        private async Task<string> UploadAsync(
            string filePath,
            string assetType,
            string contentType
        )
        {
            string assetId = await CreateAssetAsync(filePath, assetType, contentType).ConfigureAwait(false);
            return "rbxassetid://" + assetId;
        }

        private async Task<string> CreateAssetAsync(string filePath, string assetType, string contentType)
        {
            ValidateUpload(filePath, assetType);

            await UploadSlots.WaitAsync().ConfigureAwait(false);

            try
            {
                await WaitForRateSlotAsync().ConfigureAwait(false);

                string name = Path.GetFileNameWithoutExtension(filePath);
                string requestJson = BuildCreationRequestJson(
                    assetType,
                    name,
                    Program.RobloxCreatorType,
                    Program.RobloxCreatorId);

                using (var form = new MultipartFormDataContent())
                using (var requestPart = new StringContent(requestJson))
                using (var stream = File.OpenRead(filePath))
                using (var filePart = new StreamContent(stream))
                using (var request = new HttpRequestMessage(HttpMethod.Post, AssetsUrl))
                {
                    requestPart.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
                    filePart.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(contentType);
                    form.Add(requestPart, "request");
                    form.Add(filePart, "fileContent", Path.GetFileName(filePath));
                    request.Headers.Add("x-api-key", Program.RobloxApiKey);
                    request.Content = form;

                    var response = await SendWithRetryAsync(request, filePath, contentType, requestJson).ConfigureAwait(false);
                    string body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);

                    if (!response.IsSuccessStatusCode)
                        throw new Exception($"{(int)response.StatusCode} {response.ReasonPhrase}: {body}");

                    var json = JObject.Parse(body);
                    string operationPath = json.Value<string>("path");

                    if (string.IsNullOrWhiteSpace(operationPath))
                        throw new Exception("Roblox did not return an operation path.");

                    Program.Emit("progress", $"Queued {Path.GetFileName(filePath)} with Roblox.", new { phase = "uploads" });
                    string assetId = await PollOperationAsync(operationPath).ConfigureAwait(false);

                    return assetId;
                }
            }
            finally
            {
                UploadSlots.Release();
            }
        }

        private static async Task<HttpResponseMessage> SendWithRetryAsync(
            HttpRequestMessage firstRequest,
            string filePath,
            string contentType,
            string requestJson)
        {
            HttpRequestMessage request = firstRequest;

            for (int attempt = 0; attempt < 5; attempt++)
            {
                HttpResponseMessage response = await Client.SendAsync(request).ConfigureAwait(false);
                if (attempt > 0)
                    request.Dispose();
                int status = (int)response.StatusCode;
                if (status != 429 && status < 500)
                    return response;

                if (attempt == 4)
                    return response;

                response.Dispose();
                await Task.Delay((int)Math.Pow(2, attempt) * 1000).ConfigureAwait(false);
                request = CreateUploadRequest(filePath, contentType, requestJson);
            }

            throw new InvalidOperationException("Upload retry loop ended unexpectedly.");
        }

        private static HttpRequestMessage CreateUploadRequest(string filePath, string contentType, string requestJson)
        {
            var form = new MultipartFormDataContent();
            var requestPart = new StringContent(requestJson);
            var filePart = new StreamContent(File.OpenRead(filePath));
            requestPart.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
            filePart.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(contentType);
            form.Add(requestPart, "request");
            form.Add(filePart, "fileContent", Path.GetFileName(filePath));
            var request = new HttpRequestMessage(HttpMethod.Post, AssetsUrl) { Content = form };
            request.Headers.Add("x-api-key", Program.RobloxApiKey);
            return request;
        }

        private static void ValidateUpload(string filePath, string assetType)
        {
            var info = new FileInfo(filePath);
            if (info.Length > MaxRequestBytes)
                throw new InvalidDataException($"{info.Name} exceeds the 20 MB Roblox upload limit.");

            string extension = info.Extension.ToLowerInvariant();
            if (assetType == "Image" && extension != ".png")
                throw new InvalidDataException($"Unsupported image upload type: {extension}");
            if (assetType == "Mesh" && extension != ".mesh")
                throw new InvalidDataException($"Unsupported mesh upload type: {extension}");

            if (assetType == "Image")
            {
                using var image = System.Drawing.Image.FromFile(filePath);
                if (image.Width <= 0 || image.Height <= 0 || image.Width > 4096 || image.Height > 4096)
                    throw new InvalidDataException($"Unsupported image dimensions: {image.Width}x{image.Height}");
            }
        }

        private static Task WaitForRateSlotAsync()
        {
            int delayMs = 0;

            lock (RateLock)
            {
                var now = DateTime.UtcNow;

                if (nextUploadStart > now)
                    delayMs = (int)Math.Ceiling((nextUploadStart - now).TotalMilliseconds);

                nextUploadStart = (delayMs > 0 ? nextUploadStart : now).AddMilliseconds(UploadIntervalMs);
            }

            return delayMs > 0 ? Task.Delay(delayMs) : Task.CompletedTask;
        }

        private static async Task<string> PollOperationAsync(string operationPath)
        {
            string operationId = operationPath.Contains("/")
                ? operationPath.Substring(operationPath.LastIndexOf("/", StringComparison.Ordinal) + 1)
                : operationPath;

            for (int attempt = 0; attempt < 90; attempt++)
            {
                using (var request = new HttpRequestMessage(HttpMethod.Get, $"{OperationsUrl}/{operationId}"))
                {
                    request.Headers.Add("x-api-key", Program.RobloxApiKey);

                    var response = await SendOperationRequestAsync(request).ConfigureAwait(false);
                    string body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);

                    if (!response.IsSuccessStatusCode)
                        throw new Exception($"{(int)response.StatusCode} {response.ReasonPhrase}: {body}");

                    var json = JObject.Parse(body);

                    if (json.Value<bool?>("done") != true)
                    {
                        await Task.Delay(1000).ConfigureAwait(false);
                        continue;
                    }

                    var error = json["error"];
                    if (error != null && error.Type != JTokenType.Null)
                        throw new Exception(error.Value<string>("message") ?? error.ToString(Formatting.None));

                    string assetId = json["response"]?.Value<string>("assetId");

                    if (string.IsNullOrWhiteSpace(assetId))
                        throw new Exception("Roblox completed the upload without an assetId.");

                    return assetId;
                }
            }

            throw new TimeoutException("Roblox asset upload did not finish within 90 seconds.");
        }

        private static async Task<HttpResponseMessage> SendOperationRequestAsync(HttpRequestMessage firstRequest)
        {
            HttpRequestMessage request = firstRequest;
            string uri = firstRequest.RequestUri.ToString();

            for (int attempt = 0; attempt < 5; attempt++)
            {
                HttpResponseMessage response = await Client.SendAsync(request).ConfigureAwait(false);
                if (attempt > 0)
                    request.Dispose();

                int status = (int)response.StatusCode;
                if (status != 429 && status < 500)
                    return response;
                if (attempt == 4)
                    return response;

                response.Dispose();
                await Task.Delay((int)Math.Pow(2, attempt) * 1000).ConfigureAwait(false);
                request = new HttpRequestMessage(HttpMethod.Get, uri);
                request.Headers.Add("x-api-key", Program.RobloxApiKey);
            }

            throw new InvalidOperationException("Operation retry loop ended unexpectedly.");
        }

        private static Property ResolveProperty(Instance target, string property)
        {
            var prop = target.GetProperty(property);

            if (prop != null)
                return prop;

            string alias = null;

            if (target is SurfaceAppearance)
            {
                switch (property)
                {
                    case "ColorMap":
                        alias = "ColorMapContent";
                        break;
                    case "NormalMap":
                        alias = "NormalMapContent";
                        break;
                    case "RoughnessMap":
                        alias = "RoughnessMapContent";
                        break;
                    case "MetalnessMap":
                        alias = "MetalnessMapContent";
                        break;
                }
            }
            else if (target is MeshPart && (property == "MeshId" || property == "MeshID"))
            {
                alias = "MeshContent";
            }

            return alias == null ? null : target.GetProperty(alias);
        }

        internal static string RequireUploadedAssetId(string value, string localPath)
        {
            const string prefix = "rbxassetid://";
            string numericId = value?.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) == true
                ? value.Substring(prefix.Length)
                : null;

            if (!long.TryParse(numericId, out long assetId) || assetId <= 0)
                throw new InvalidOperationException($"Upload did not produce a Roblox asset id for {localPath}.");

            return prefix + numericId;
        }

        private sealed class DelegateUploader : IRobloxAssetUploader
        {
            private readonly Func<string, string, string, Task<string>> upload;

            public DelegateUploader(Func<string, string, string, Task<string>> upload)
            {
                this.upload = upload;
            }

            public Task<string> UploadAsync(string filePath, string assetType, string contentType)
            {
                return upload(filePath, assetType, contentType);
            }
        }

        private static void RequireUploadCredentials()
        {
            if (!Program.UploadAssets)
                throw new InvalidOperationException("This build requires Roblox asset uploads; local asset paths are not supported.");
            if (!Program.HasRobloxUploadCredentials)
                throw new InvalidOperationException("Roblox upload credentials are required; local asset paths are not supported.");
        }

        private static string NormalizeLocalPath(string localPath)
        {
            if (localPath.EndsWith(".vtf", StringComparison.OrdinalIgnoreCase))
                localPath = Path.ChangeExtension(localPath, ".png");

            return localPath.Replace('\\', '/');
        }

        private static string TrimName(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return "source2roblox_asset";

            return name.Length > 50 ? name.Substring(0, 50) : name;
        }

        internal static string BuildCreationRequestJson(
            string assetType,
            string name,
            string creatorType,
            string creatorId)
        {
            object creator = creatorType == "group"
                ? new { groupId = creatorId } as object
                : new { userId = creatorId };

            return JsonConvert.SerializeObject(new
            {
                assetType,
                displayName = TrimName(name),
                description = "Generated by Source2Roblox",
                creationContext = new
                {
                    creator,
                    assetPrivacy = UploadPrivacy
                }
            });
        }
    }
}
