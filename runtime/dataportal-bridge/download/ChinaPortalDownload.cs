using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Eplan.EplSDK.WebView2WebControl.HostObjects;
using Eplan.IdentityClient.Authentification;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

internal sealed class PortalFailure(string code) : Exception
{
    internal string Code { get; } = code;
}

internal static class ChinaPortalDownload
{
    private const string Portal = "https://dataportal.eplan.com.cn/api/";
    private const string ProviderHost = "fileprovider.eplan.com.cn";
    private const string ChinaBlobSuffix = ".blob.core.chinacloudapi.cn";

    internal static async Task Run(DownloadRequest job, string folder, JObject report,
        SynchronizationContext? hostContext, CancellationToken token)
    {
        report["stage"] = "currentIdentity";
        using var profileTimeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        profileTimeout.CancelAfter(TimeSpan.FromSeconds(25));
        var pending = await OnHost(hostContext, () => EIdentityClient.Instance.GetUserProfile(),
            profileTimeout.Token).ConfigureAwait(false);
        var profile = await pending.WaitAsync(profileTimeout.Token).ConfigureAwait(false);
        report["profileStatus"] = profile.StatusCode.ToString();
        report["chinaIdentity"] = profile.IdentityServiceUrl == "https://identityservice.eplan.com.cn/";
        if (!profile.IsSuccess || (bool)report["chinaIdentity"]! != true)
            throw new PortalFailure("chinaLoginRequired");

        var (authorization, client) = await OnHost(hostContext, () =>
        {
            HttpClient http = null!;
            var result = EIdentityClient.Instance.GetHttpClient("DataPortal", Portal, ref http);
            return (result, http);
        }, token).ConfigureAwait(false);
        report["httpClientStatus"] = authorization.StatusCode.ToString();
        if (!authorization.IsSuccess || client == null)
        {
            client?.Dispose();
            throw new PortalFailure("portalClientUnavailable");
        }

        using (client)
        {
            client.Timeout = Timeout.InfiniteTimeSpan;
            using (await SendPortal(client, HttpMethod.Get, "basketitems?page%5Blimit%5D=1", null, null,
                report, "protectedRequest", token).ConfigureAwait(false))
            {
            }

            report["stage"] = "platformDeclaration";
            JObject declaration = await OnHost(hostContext, ReadPlatformDeclaration, token).ConfigureAwait(false);
            report["licenseSource"] = "Current EPLAN 2027 process, public platform getters";
            string session = Guid.NewGuid().ToString();
            using (await SendPortal(client, HttpMethod.Get, "authorization", session, null,
                report, "authorization", token).ConfigureAwait(false))
            {
            }
            using (var response = await SendPortal(client, HttpMethod.Post, "license", session, declaration,
                report, "license", token).ConfigureAwait(false))
            {
                var result = await ReadObject(response.Content, token).ConfigureAwait(false);
                string? license = (string?)result["lopt"];
                if (!int.TryParse(license, NumberStyles.None, CultureInfo.InvariantCulture, out int option) || option <= 1)
                    throw new PortalFailure("portalLicenseRejected");
                report["portalLicenseResult"] = license;
            }

            declaration["request_ids"] = new JArray(job.PartIds);
            JObject manifest;
            using (var response = await SendPortal(client, HttpMethod.Post, "download/manifest/part",
                session, declaration, report, "manifest", token).ConfigureAwait(false))
            {
                manifest = await ReadObject(response.Content, token).ConfigureAwait(false);
                if (response.Content.Headers.ContentLength is long contentLength)
                    report["manifestResponseBytes"] = contentLength;
            }

            report["stage"] = "validateManifest";
            var files = ValidateManifest(manifest, job, report);
            string providerToken;
            using (var response = await SendPortal(client, HttpMethod.Get, "token/fileprovider", session,
                null, report, "fileProviderToken", token).ConfigureAwait(false))
            {
                JObject body = await ReadObject(response.Content, token).ConfigureAwait(false);
                providerToken = (string?)body.SelectToken("data.attributes.token") ?? "";
                if (providerToken.Length == 0 || providerToken.Any(c => char.IsWhiteSpace(c) || char.IsControl(c)))
                    throw new PortalFailure("fileProviderTokenUnavailable");
            }

            await DownloadFiles(files, folder, session, providerToken, report, token).ConfigureAwait(false);
        }
    }

    private static Task<T> OnHost<T>(SynchronizationContext? context, Func<T> action, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (context == null)
            return Task.FromResult(action());

        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        context.Post(_ =>
        {
            try
            {
                token.ThrowIfCancellationRequested();
                completion.TrySetResult(action());
            }
            catch (Exception error)
            {
                completion.TrySetException(error);
            }
        }, null);
        return completion.Task.WaitAsync(token);
    }

    private static JObject ReadPlatformDeclaration()
    {
        var host = new EplWebControlInfo();
        var declaration = new JObject
        {
            ["eplan_version"] = host.EplanVersion,
            ["eplan_variant"] = host.EplanVariant,
            ["serial_number"] = host.SerialNumber,
            ["license_options"] = host.LicenseOptions,
            ["product_name"] = host.ProductName,
            ["checksum"] = host.GetLicenseHash()
        };
        if (declaration.Properties().Any(item => string.IsNullOrWhiteSpace((string?)item.Value)))
            throw new PortalFailure("platformDeclarationUnavailable");
        return declaration;
    }

    private static async Task<HttpResponseMessage> SendPortal(HttpClient client, HttpMethod method,
        string path, string? session, JObject? body, JObject report, string stage, CancellationToken token)
    {
        report["stage"] = stage;
        using var request = new HttpRequestMessage(method, Portal + path);
        if (session != null)
            request.Headers.Add("session-id", session);
        if (body != null)
            request.Content = new StringContent(body.ToString(Formatting.None), Encoding.UTF8, "application/json");

        var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        report[stage + "HttpStatus"] = (int)response.StatusCode;
        if (response.IsSuccessStatusCode)
            return response;

        response.Dispose();
        throw new PortalFailure(stage + "RequestFailed");
    }

    private sealed record PortalFile(string Locator, long Size, string Checksum, string Type, string? Name, Uri Endpoint);

    private static async Task<JObject> ReadObject(HttpContent content, CancellationToken token)
    {
        using Stream stream = await content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var text = new StreamReader(stream, Encoding.UTF8);
        using var json = new JsonTextReader(text) { DateParseHandling = DateParseHandling.None };
        var result = await JObject.LoadAsync(json, token).ConfigureAwait(false);
        while (await json.ReadAsync(token).ConfigureAwait(false))
            if (json.TokenType != JsonToken.Comment)
                throw new JsonReaderException("Unexpected trailing JSON");
        return result;
    }

    private static IReadOnlyList<PortalFile> ValidateManifest(JObject manifest, DownloadRequest job, JObject report)
    {
        if (manifest["packages"] is not JArray packages)
            throw new PortalFailure("missingManifestPackages");

        report["returnedPackageCount"] = packages.Count;
        var expected = new HashSet<string>(job.ExpectedPartNumbers, StringComparer.Ordinal);
        var uniqueFiles = new Dictionary<string, PortalFile>(StringComparer.Ordinal);
        var sanitized = new JArray();
        long fileEntries = 0;
        long bytes = 0;
        foreach (JToken package in packages)
        {
            if (package is not JObject)
                throw new PortalFailure("invalidManifestPackage");
            if ((string?)package["mainPart"] != "1")
                continue;

            string? number = (string?)package["partNumber"];
            if (number == null || !expected.Remove(number))
                throw new PortalFailure("manifestPartIdentityMismatch");
            if (package["items"] is not JArray items || items.Count == 0)
                throw new PortalFailure("emptyMainPackage");

            var cleanItems = new JArray();
            foreach (JToken entry in items)
            {
                if (entry is not JObject item || item["filesize"]?.Type != JTokenType.Integer)
                    throw new PortalFailure("invalidManifestItem");

                string locator = (string?)item["locator"] ?? "";
                if (!long.TryParse(item["filesize"]!.ToString(Formatting.None), NumberStyles.None,
                        CultureInfo.InvariantCulture, out long size))
                    throw new PortalFailure("invalidManifestFileMetadata");
                string checksum = (string?)item["checksum"] ?? "";
                string type = (string?)item["type"] ?? "";
                string? name = (string?)item["name"];
                if (locator.Length == 0 || locator.Any(char.IsControl) ||
                    !Regex.IsMatch(checksum, @"\A(?:[0-9a-fA-F]{32}|[0-9a-fA-F]{40}|[0-9a-fA-F]{64})\z") ||
                    type.Length == 0 || type.Any(char.IsControl))
                    throw new PortalFailure("invalidManifestFileMetadata");

                if (!TryHttps((string?)item["url"], out Uri? endpoint) || endpoint.Host != ProviderHost)
                    throw new PortalFailure("unexpectedFileProviderEndpoint");

                var file = new PortalFile(locator, size, checksum.ToLowerInvariant(), type, name, endpoint);
                if (uniqueFiles.TryGetValue(locator, out PortalFile? existing))
                {
                    if (existing.Size != file.Size || existing.Checksum != file.Checksum || existing.Type != file.Type)
                        throw new PortalFailure("conflictingManifestLocators");
                }
                else
                {
                    uniqueFiles.Add(locator, file);
                }

                fileEntries++;
                bytes = checked(bytes + size);
                cleanItems.Add(new JObject
                {
                    ["locator"] = locator,
                    ["filesize"] = size,
                    ["checksum"] = file.Checksum,
                    ["type"] = type,
                    ["name"] = name
                });
            }
            sanitized.Add(new JObject
            {
                ["partNumber"] = number,
                ["checksum"] = (string?)package["checksum"],
                ["mainPart"] = "1",
                ["items"] = cleanItems
            });
        }
        if (expected.Count != 0)
            throw new PortalFailure("manifestPartIdentityMismatch");

        report["packages"] = sanitized;
        report["selectedPackageCount"] = sanitized.Count;
        report["optionalPartPackagesIncluded"] = false;
        report["manifestFileCount"] = fileEntries;
        report["manifestBytes"] = bytes;
        return uniqueFiles.Values.ToArray();
    }

    private static bool TryHttps(string? raw, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Uri? uri) =>
        Uri.TryCreate(raw, UriKind.Absolute, out uri) && uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort &&
        string.IsNullOrEmpty(uri.UserInfo) && string.IsNullOrEmpty(uri.Fragment);

    private static HttpClient CreateDirectClient() => new(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        UseProxy = false
    })
    {
        Timeout = Timeout.InfiniteTimeSpan
    };

    private static async Task DownloadFiles(IReadOnlyList<PortalFile> files, string folder, string session,
        string providerToken, JObject report, CancellationToken token)
    {
        string output = Path.Combine(folder, "downloads");
        Directory.CreateDirectory(output);
        if ((File.GetAttributes(output) & FileAttributes.ReparsePoint) != 0)
            throw new IOException();

        var downloaded = new JArray();
        report["downloadDirectory"] = output;
        report["downloadedFiles"] = downloaded;
        report["completeFilesDownloaded"] = false;
        report["fileRequestsUseSystemProxy"] = false;
        using HttpClient provider = CreateDirectClient();
        using HttpClient storage = CreateDirectClient();
        provider.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", providerToken);
        provider.DefaultRequestHeaders.Add("session-id", session);
        foreach (PortalFile file in files)
        {
            report["stage"] = "fileProvider";
            JObject providerInfo;
            using (var response = await provider.GetAsync(file.Endpoint, HttpCompletionOption.ResponseHeadersRead,
                token).ConfigureAwait(false))
            {
                if (!response.IsSuccessStatusCode)
                {
                    report["failedHttpStatus"] = (int)response.StatusCode;
                    throw new PortalFailure("fileProviderRequestFailed");
                }
                providerInfo = await ReadObject(response.Content, token).ConfigureAwait(false);
            }

            if (providerInfo["size"]?.Type != JTokenType.Integer || (long)providerInfo["size"]! != file.Size)
                throw new PortalFailure("fileProviderSizeMismatch");
            string? accessKey = (string?)providerInfo["accessKey"];
            if (string.IsNullOrEmpty(accessKey) ||
                !TryHttps((string?)providerInfo["uri"] + accessKey, out Uri? location) ||
                !location.Host.EndsWith(ChinaBlobSuffix, StringComparison.OrdinalIgnoreCase) ||
                string.IsNullOrEmpty(location.Query))
                throw new PortalFailure("unexpectedStorageEndpoint");

            report["stage"] = "storage";
            string extension = Path.GetExtension(file.Locator);
            if (!Regex.IsMatch(extension, @"\A\.[a-zA-Z0-9]{1,10}\z"))
                extension = ".bin";
            string filename = $"file-{downloaded.Count + 1:D4}{extension}";
            var (algorithm, sha256) = await ReadStorage(storage, location, file.Size, file.Checksum,
                Path.Combine(output, filename), report, token).ConfigureAwait(false);
            downloaded.Add(new JObject
            {
                ["locator"] = file.Locator,
                ["type"] = file.Type,
                ["name"] = file.Name,
                ["relativeFile"] = filename,
                ["bytes"] = file.Size,
                ["sha256"] = sha256,
                ["manifestChecksumAlgorithm"] = algorithm,
                ["manifestChecksumVerified"] = true,
                ["storageHost"] = location.Host
            });
        }
        report["completeFilesDownloaded"] = true;
    }

    private static async Task<(string Algorithm, string Sha256)> ReadStorage(HttpClient client, Uri location,
        long size, string checksum, string target, JObject report, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(40));
        using var response = await client.GetAsync(location, HttpCompletionOption.ResponseHeadersRead,
            timeout.Token).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            report["failedHttpStatus"] = (int)response.StatusCode;
            throw new PortalFailure("storageRequestFailed");
        }
        if (response.Content.Headers.ContentLength is long declared && declared != size)
            throw new PortalFailure("storageSizeMismatch");

        HashAlgorithmName algorithm = checksum.Length switch
        {
            32 => HashAlgorithmName.MD5,
            40 => HashAlgorithmName.SHA1,
            _ => HashAlgorithmName.SHA256
        };
        using var sha256 = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var manifestHash = algorithm == HashAlgorithmName.SHA256 ? null : IncrementalHash.CreateHash(algorithm);
        using Stream source = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
        string temporary = target + "." + Guid.NewGuid().ToString("N") + ".partial";
        byte[] buffer = new byte[81920];
        try
        {
            long received = 0;
            using (var destination = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                buffer.Length, useAsync: true))
            {
                while (true)
                {
                    timeout.CancelAfter(TimeSpan.FromSeconds(40));
                    int count = await source.ReadAsync(buffer.AsMemory(), timeout.Token).ConfigureAwait(false);
                    if (count == 0)
                        break;
                    if (count > size - received)
                        throw new PortalFailure("storageSizeMismatch");
                    await destination.WriteAsync(buffer.AsMemory(0, count), timeout.Token).ConfigureAwait(false);
                    sha256.AppendData(buffer, 0, count);
                    manifestHash?.AppendData(buffer, 0, count);
                    received += count;
                }
            }
            if (received != size)
                throw new PortalFailure("storageSizeMismatch");
            string sha = Convert.ToHexString(sha256.GetHashAndReset()).ToLowerInvariant();
            string digest = manifestHash == null ? sha : Convert.ToHexString(manifestHash.GetHashAndReset());
            if (!string.Equals(digest, checksum, StringComparison.OrdinalIgnoreCase))
                throw new PortalFailure("manifestChecksumMismatch");
            token.ThrowIfCancellationRequested();
            File.Move(temporary, target);
            return (algorithm.Name!, sha);
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}
