using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

internal sealed class WindowsUpdate
{
    private const string ReleasesUrl = "https://api.github.com/repos/andpzk/faza/releases?per_page=100";
    private const string DownloadPrefix = "https://github.com/andpzk/faza/releases/download/";
    private const string StagePrefix = ".faza-update-";
    private const string WorkerName = "apply.exe";
    private const string PendingName = "pending.exe";
    private const string PreviousName = "previous.exe";
    private const int MaxAssetBytes = 32 * 1024 * 1024;
    private static readonly HttpClient Http = CreateClient();
    internal readonly Version Version;
    private readonly Uri url;
    private readonly string sha256;
    private readonly int size;

    private WindowsUpdate(Version version, Uri url, string sha256, int size)
    {
        Version = version;
        this.url = url;
        this.sha256 = sha256;
        this.size = size;
    }

    private static HttpClient CreateClient()
    {
        var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        {
            Timeout = TimeSpan.FromSeconds(30),
            MaxResponseContentBufferSize = MaxAssetBytes
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("FazaWindows");
        return client;
    }

    internal static async Task<WindowsUpdate> Check(Version installed)
    {
        using (var request = new HttpRequestMessage(HttpMethod.Get, ReleasesUrl))
        {
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
            using (var response = await Http.SendAsync(request).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                return Find(await response.Content.ReadAsStringAsync().ConfigureAwait(false), installed);
            }
        }
    }

    internal static WindowsUpdate Find(string json, Version installed)
    {
        var releases = new JavaScriptSerializer().DeserializeObject(json) as object[];
        if (releases == null) throw new InvalidDataException("Invalid releases response.");
        WindowsUpdate latest = null;
        foreach (var release in releases)
        {
            var tag = Field(release, "tag_name") as string;
            Version version;
            if (!Equals(Field(release, "draft"), false) || !Equals(Field(release, "prerelease"), false) ||
                tag == null || !tag.StartsWith("windows-v", StringComparison.Ordinal) ||
                !TryVersion(tag.Substring("windows-v".Length), out version) || version <= installed ||
                (latest != null && version <= latest.Version)) continue;

            var url = DownloadPrefix + tag + "/Faza.exe";
            var assets = Field(release, "assets") as object[];
            if (assets == null) continue;
            foreach (var asset in assets)
            {
                var size = Field(asset, "size") as int?;
                var digest = Field(asset, "digest") as string;
                if (Equals(Field(asset, "name"), "Faza.exe") && Equals(Field(asset, "state"), "uploaded") &&
                    Equals(Field(asset, "browser_download_url"), url) && size > 0 && size <= MaxAssetBytes &&
                    digest != null && Regex.IsMatch(digest, @"\Asha256:[0-9a-fA-F]{64}\z"))
                {
                    latest = new WindowsUpdate(version, new Uri(url), digest.Substring(7), size.Value);
                    break;
                }
            }
        }
        return latest;
    }

    private static object Field(object value, string key)
    {
        var fields = value as Dictionary<string, object>;
        object field;
        return fields != null && fields.TryGetValue(key, out field) ? field : null;
    }

    private static bool TryVersion(string text, out Version version)
    {
        version = null;
        return text != null && Regex.IsMatch(text, @"\A[0-9]{1,6}\.[0-9]{1,6}\.[0-9]{1,6}\z") &&
            System.Version.TryParse(text, out version) && version.ToString() == text;
    }

    internal static bool IsAssetRedirect(Uri target)
    {
        return target != null && target.IsAbsoluteUri && target.Scheme == Uri.UriSchemeHttps && target.IsDefaultPort &&
            target.UserInfo.Length == 0 && (target.Host == "release-assets.githubusercontent.com" || target.Host == "objects.githubusercontent.com");
    }

    private async Task Download(string destination)
    {
        var target = url;
        for (var redirects = 0; redirects <= 3; redirects++)
        {
            using (var response = await Http.GetAsync(target).ConfigureAwait(false))
            {
                if ((int)response.StatusCode >= 300 && (int)response.StatusCode < 400)
                {
                    target = response.Headers.Location;
                    if (!IsAssetRedirect(target)) throw new InvalidDataException("Unexpected GitHub asset redirect.");
                    continue;
                }
                response.EnsureSuccessStatusCode();
                var content = await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                if (content.Length != size) throw new InvalidDataException("Unexpected update file size.");
                File.WriteAllBytes(destination, content);
                return;
            }
        }
        throw new InvalidDataException("Too many GitHub asset redirects.");
    }

    internal async Task Start(string executable)
    {
        var stage = Path.Combine(Path.GetDirectoryName(executable), StagePrefix + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        try
        {
            var pending = Path.Combine(stage, PendingName);
            await Download(pending).ConfigureAwait(false);
            Verify(pending, Version, sha256, size);
            var worker = Path.Combine(stage, WorkerName);
            File.Copy(executable, worker);
            using (var parent = Process.GetCurrentProcess())
            using (Launch(worker, string.Format(CultureInfo.InvariantCulture, "--apply-update \"{0}\" {1} {2} {3} {4} {5}",
                Path.GetFileName(executable), parent.Id, parent.StartTime.ToUniversalTime().Ticks, Version, sha256, size))) { }
        }
        catch
        {
            TryDelete(Path.Combine(stage, PendingName));
            TryDelete(Path.Combine(stage, WorkerName));
            TryRemoveFolder(stage);
            throw;
        }
    }

    private static void Verify(string path, Version version, string digest, int size)
    {
        using (var stream = File.OpenRead(path))
        using (var hash = SHA256.Create())
        {
            if (stream.Length != size || !string.Equals(digest,
                BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", ""), StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Update file checksum mismatch.");
        }
        var info = FileVersionInfo.GetVersionInfo(path);
        if (info.ProductName != "Фаза" || info.ProductVersion != version.ToString())
            throw new InvalidDataException("Unexpected update executable version.");
    }

    internal static string Apply(string worker, string[] args)
    {
        var stage = Path.GetDirectoryName(worker);
        var directory = Path.GetDirectoryName(stage);
        var stageName = Path.GetFileName(stage);
        Guid token;
        Version version;
        int parentId, size;
        long parentStart;
        if (args.Length != 7 || Path.GetFileName(worker) != WorkerName || directory == null ||
            !stageName.StartsWith(StagePrefix, StringComparison.Ordinal) ||
            !Guid.TryParseExact(stageName.Substring(StagePrefix.Length), "N", out token) ||
            Path.GetFileName(args[1]) != args[1] || !string.Equals(Path.GetExtension(args[1]), ".exe", StringComparison.OrdinalIgnoreCase) ||
            !int.TryParse(args[2], NumberStyles.None, CultureInfo.InvariantCulture, out parentId) || parentId <= 0 ||
            !long.TryParse(args[3], NumberStyles.None, CultureInfo.InvariantCulture, out parentStart) ||
            !TryVersion(args[4], out version) || !Regex.IsMatch(args[5], @"\A[0-9a-fA-F]{64}\z") ||
            !int.TryParse(args[6], NumberStyles.None, CultureInfo.InvariantCulture, out size) || size <= 0 || size > MaxAssetBytes)
            return "Некоректний пакет оновлення «Фази».";

        var target = Path.Combine(directory, args[1]);
        var pending = Path.Combine(stage, PendingName);
        var previous = Path.Combine(stage, PreviousName);
        var replaced = false;
        var canRestart = false;
        try
        {
            var installed = FileVersionInfo.GetVersionInfo(target);
            Version current;
            if (installed.ProductName != "Фаза" || !TryVersion(installed.ProductVersion, out current) || version <= current)
                throw new InvalidDataException("Unexpected installed executable.");
            WaitForParent(parentId, parentStart);
            canRestart = true;
            Verify(pending, version, args[5], size);
            using (var ready = new EventWaitHandle(false, EventResetMode.ManualReset, ReadyName(token)))
            {
                File.Replace(pending, target, previous);
                replaced = true;
                using (var child = Launch(target, "--update-ready " + token.ToString("N")))
                {
                    var timer = Stopwatch.StartNew();
                    while (!child.HasExited && timer.Elapsed < TimeSpan.FromSeconds(25))
                    {
                        if (!ready.WaitOne(250) || child.HasExited) continue;
                        TryDelete(previous);
                        return null;
                    }
                    if (!child.HasExited) child.Kill();
                    if (!child.WaitForExit(5000)) throw new IOException("The new version did not close.");
                }
            }
        }
        catch (Exception error)
        {
            if (!IsExpected(error)) throw;
        }

        try
        {
            if (replaced) File.Replace(previous, target, Path.Combine(stage, "failed.exe"));
            if (canRestart) using (Launch(target, "")) { }
            return "Не вдалося оновити «Фазу». Доступна попередня версія.";
        }
        catch (Exception error)
        {
            if (!IsExpected(error)) throw;
            return File.Exists(previous) ? "Не вдалося повернути попередню версію. Резервна копія: " + previous :
                "Не вдалося перезапустити «Фазу». Відкрий файл вручну.";
        }
    }

    private static void WaitForParent(int id, long started)
    {
        Process parent;
        try { parent = Process.GetProcessById(id); }
        catch (ArgumentException) { return; }
        using (parent)
        {
            if (parent.HasExited) return;
            var sameProcess = false;
            try { sameProcess = parent.StartTime.ToUniversalTime().Ticks == started; }
            catch (InvalidOperationException) { if (!parent.HasExited) throw; }
            if (sameProcess && !parent.WaitForExit(15000)) throw new IOException("The current version did not close.");
        }
    }

    internal static bool SignalReady(string executable, string[] args)
    {
        Guid token;
        if (args.Length != 2 || args[0] != "--update-ready" || !Guid.TryParseExact(args[1], "N", out token)) return false;
        try { using (var ready = EventWaitHandle.OpenExisting(ReadyName(token))) ready.Set(); }
        catch (WaitHandleCannotBeOpenedException) { return false; }
        catch (UnauthorizedAccessException) { return false; }

        var stage = Path.Combine(Path.GetDirectoryName(executable), StagePrefix + token.ToString("N"));
        Task.Run(() =>
        {
            for (var attempt = 0; attempt < 8; attempt++)
            {
                Thread.Sleep(250);
                TryDelete(Path.Combine(stage, WorkerName));
                if (TryRemoveFolder(stage)) return;
            }
        });
        return true;
    }

    private static string ReadyName(Guid token) { return @"Local\FazaUpdateReady-" + token.ToString("N"); }

    private static Process Launch(string executable, string args)
    {
        return Process.Start(new ProcessStartInfo(executable, args)
        {
            WorkingDirectory = Path.GetDirectoryName(executable),
            UseShellExecute = false
        });
    }

    internal static bool IsExpected(Exception error)
    {
        return error is IOException || error is InvalidDataException || error is UnauthorizedAccessException ||
            error is Win32Exception || error is HttpRequestException || error is OperationCanceledException ||
            error is ArgumentException || error is InvalidOperationException;
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static bool TryRemoveFolder(string path)
    {
        try { Directory.Delete(path); return true; }
        catch (DirectoryNotFoundException) { return true; }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }
}
