using System.IO;
using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using Eplan.EplApi.ApplicationFramework;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

[assembly: SupportedOSPlatform("windows")]

public sealed class PortalBridgeAddIn : IEplAddIn
{
    private const string BridgeVersion = "1.1.1";
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly object LifecycleLock = new();
    private static CancellationTokenSource? shutdown;
    private static Task? listener;
    private static volatile SynchronizationContext? hostContext;

    public bool OnRegister(ref bool loadOnStart)
    {
        loadOnStart = true;
        // A module registered in an already-open session may not receive OnInitGui.
        StartListener();
        return true;
    }

    public bool OnInit() => true;

    public bool OnInitGui()
    {
        StartListener();
        return true;
    }

    public bool OnExit() => StopListener();

    public bool OnUnregister() => StopListener();

    private static void StartListener()
    {
        lock (LifecycleLock)
        {
            SynchronizationContext? context = SynchronizationContext.Current;
            if (context != null && context.GetType() != typeof(SynchronizationContext))
                hostContext = context;
            if (listener is { IsCompleted: false })
                return;

            shutdown?.Dispose();
            shutdown = new CancellationTokenSource();
            CancellationToken token = shutdown.Token;
            listener = Task.Run(() => Listen(token));
        }
    }

    private static bool StopListener()
    {
        lock (LifecycleLock)
            shutdown?.Cancel();
        return true;
    }

    private static async Task Listen(CancellationToken shutdownToken)
    {
        string name = $"EplanEngineering.DataPortal.2027.{Environment.ProcessId}";
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        SecurityIdentifier user = identity.User ?? throw new InvalidOperationException();
        var security = new PipeSecurity();
        security.SetOwner(user);
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null),
            PipeAccessRights.FullControl, AccessControlType.Deny));
        security.AddAccessRule(new PipeAccessRule(user, PipeAccessRights.FullControl, AccessControlType.Allow));

        while (!shutdownToken.IsCancellationRequested)
        {
            try
            {
                using var pipe = NamedPipeServerStreamAcl.Create(name, PipeDirection.InOut, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 0, security);
                await pipe.WaitForConnectionAsync(shutdownToken).ConfigureAwait(false);
                await HandleClient(pipe, shutdownToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (shutdownToken.IsCancellationRequested)
            {
                return;
            }
            catch (IOException)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(150), shutdownToken).ConfigureAwait(false);
            }
            catch (UnauthorizedAccessException)
            {
                // A pre-existing endpoint with another owner cannot be reused.
                return;
            }
        }
    }

    private static async Task HandleClient(Stream pipe, CancellationToken shutdownToken)
    {
        JObject response;
        try
        {
            string json = await ReadRequest(pipe, shutdownToken).ConfigureAwait(false);
            using var reader = new JsonTextReader(new StringReader(json)) { MaxDepth = 8, DateParseHandling = DateParseHandling.None };
            JObject request = JObject.Load(reader, new JsonLoadSettings
            {
                DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error
            });
            if (reader.Read())
                throw new ArgumentException();

            string? operation = request["operation"]?.Type == JTokenType.String ? (string?)request["operation"] : null;
            response = operation switch
            {
                "status" when request.Count == 1 => NewResponse("status", true),
                "download" => await RunDownload(DownloadRequest.Parse(request), shutdownToken).ConfigureAwait(false),
                _ => Failure("invalidRequest")
            };
        }
        catch (OperationCanceledException) when (!shutdownToken.IsCancellationRequested)
        {
            response = Failure("requestTimeout");
        }
        catch (Exception error) when (error is JsonException or ArgumentException)
        {
            response = Failure("invalidRequest");
        }

        using var writer = new StreamWriter(pipe, Utf8, 8192, leaveOpen: true);
        using var output = new JsonTextWriter(writer);
        await response.WriteToAsync(output, shutdownToken).ConfigureAwait(false);
        await output.FlushAsync(shutdownToken).ConfigureAwait(false);
        await writer.WriteLineAsync(ReadOnlyMemory<char>.Empty, shutdownToken).ConfigureAwait(false);
        await writer.FlushAsync(shutdownToken).ConfigureAwait(false);
    }

    private static async Task<string> ReadRequest(Stream pipe, CancellationToken token)
    {
        using var input = new MemoryStream();
        using var idle = CancellationTokenSource.CreateLinkedTokenSource(token);
        byte[] buffer = new byte[8192];
        while (true)
        {
            idle.CancelAfter(TimeSpan.FromSeconds(5));
            int count = await pipe.ReadAsync(buffer.AsMemory(), idle.Token).ConfigureAwait(false);
            if (count == 0)
                throw new ArgumentException();
            int end = Array.IndexOf(buffer, (byte)'\n', 0, count);
            input.Write(buffer, 0, end >= 0 ? end : count);
            if (end >= 0)
                return Utf8.GetString(input.GetBuffer(), 0, checked((int)input.Length));
        }
    }

    private static JObject NewResponse(string operation, bool success) => new()
    {
        ["operation"] = operation,
        ["success"] = success,
        ["finished"] = true,
        ["pid"] = Environment.ProcessId,
        ["runtime"] = Environment.Version.ToString(),
        ["bridgeVersion"] = BridgeVersion
    };

    private static JObject Failure(string reason)
    {
        JObject response = NewResponse("request", false);
        response["error"] = reason;
        return response;
    }

    private static async Task<JObject> RunDownload(DownloadRequest request, CancellationToken shutdownToken)
    {
        JObject report = NewResponse("download", false);
        report["jobId"] = request.JobId;
        report["startedAt"] = DateTimeOffset.Now;
        report["finished"] = false;
        report["productionDatabaseOpened"] = false;
        string? reportPath = null;

        try
        {
            report["stage"] = "claim";
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrEmpty(local) || !Path.IsPathFullyQualified(local))
                throw new IOException();

            string jobs = Path.Combine(local, "EplanEngineering", "DataPortal2027", "jobs");
            Directory.CreateDirectory(jobs);
            string folder = Path.Combine(jobs, request.JobId);
            Directory.CreateDirectory(folder);
            if ((File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0)
                throw new IOException();

            // The claim persists on crash so a disconnected client cannot repeat a portal request.
            string claimPath = Path.Combine(folder, "accepted.lock");
            try
            {
                using var claim = new FileStream(claimPath, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
                claim.WriteByte(1);
            }
            catch (IOException) when (File.Exists(claimPath))
            {
                report["error"] = "jobIdAlreadyUsed";
                report["resultPath"] = Path.Combine(folder, "portal-result.json");
                return Finish(report);
            }

            reportPath = Path.Combine(folder, "portal-result.json");
            report["resultPath"] = reportPath;
            report["requestedPartIds"] = new JArray(request.PartIds);
            report["expectedPartNumbers"] = new JArray(request.ExpectedPartNumbers);
            report["stage"] = "accepted";
            SaveReport(reportPath, report);

            await ChinaPortalDownload.Run(request, folder, report, hostContext, shutdownToken).ConfigureAwait(false);
            report["stage"] = "complete";
            report["success"] = true;
        }
        catch (PortalFailure error)
        {
            report["error"] = error.Code;
        }
        catch (OperationCanceledException)
        {
            report["error"] = shutdownToken.IsCancellationRequested ? "bridgeStopping" : "downloadTimeout";
        }
        catch (Exception error)
        {
            // Messages can contain request URLs and credentials. Emit only structured diagnostics.
            Exception root = error.GetBaseException();
            report["errorType"] = root.GetType().FullName;
            report["hresult"] = root.HResult;
            if (root is System.Net.Sockets.SocketException socket)
                report["socketError"] = socket.SocketErrorCode.ToString();
        }

        Finish(report);
        if (reportPath != null)
        {
            try
            {
                SaveReport(reportPath, report);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                report["success"] = false;
                report["error"] = "reportWriteFailed";
            }
        }
        return report;
    }

    private static JObject Finish(JObject report)
    {
        report["finished"] = true;
        report["finishedAt"] = DateTimeOffset.Now;
        return report;
    }

    private static void SaveReport(string path, JObject report)
    {
        string temporary = path + ".tmp";
        using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            using (var text = new StreamWriter(file, Utf8, 8192, leaveOpen: true))
            using (var json = new JsonTextWriter(text) { Formatting = Formatting.Indented })
            {
                report.WriteTo(json);
                json.Flush();
            }
            file.Flush(flushToDisk: true);
        }
        File.Move(temporary, path, overwrite: true);
    }
}

internal sealed record DownloadRequest(string JobId, long[] PartIds, string[] ExpectedPartNumbers)
{
    internal static DownloadRequest Parse(JObject request)
    {
        if (request.Count != 4 || request["jobId"]?.Type != JTokenType.String ||
            request["partIds"] is not JArray ids || request["expectedPartNumbers"] is not JArray numbers ||
            ids.Count == 0 || ids.Count != numbers.Count)
            throw new ArgumentException();

        string jobId = (string)request["jobId"]!;
        if (!Regex.IsMatch(jobId, @"\A[0-9a-f]{32}\z"))
            throw new ArgumentException();

        var partIds = new long[ids.Count];
        var partNumbers = new string[numbers.Count];
        var seenIds = new HashSet<long>();
        var seenNumbers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int index = 0; index < ids.Count; index++)
        {
            if (ids[index].Type != JTokenType.Integer || !long.TryParse(ids[index].ToString(Formatting.None), out long id) ||
                id <= 0 || !seenIds.Add(id) || numbers[index].Type != JTokenType.String)
                throw new ArgumentException();

            string number = (string)numbers[index]!;
            if (number.Length == 0 || number != number.Trim() ||
                number.Any(char.IsControl) || !seenNumbers.Add(number))
                throw new ArgumentException();

            partIds[index] = id;
            partNumbers[index] = number;
        }
        return new DownloadRequest(jobId, partIds, partNumbers);
    }
}
