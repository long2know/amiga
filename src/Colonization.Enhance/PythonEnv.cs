using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace Colonization.Enhance;

/// <summary>
/// Shared Python virtual environment for the helper scripts in <c>tools/enhance</c>: <c>&lt;cache&gt;/venv</c>, or the
/// interpreter in <c>$COLONIZATION_ENHANCE_PYTHON</c> (used as-is, nothing installed). Each requirements file is
/// pip-installed once; a stamp file records its hash.
/// </summary>
public static class PythonEnv
{
    private static readonly object Sync = new();

    public static string Ensure(EnhanceContext ctx, params string[] requirementFiles)
    {
        var env = Environment.GetEnvironmentVariable("COLONIZATION_ENHANCE_PYTHON");
        if (!string.IsNullOrEmpty(env)) return env;
        lock (Sync)
        {
            string venv = Path.Combine(ctx.CacheDir, "venv");
            string py = OperatingSystem.IsWindows() ? Path.Combine(venv, "Scripts", "python.exe") : Path.Combine(venv, "bin", "python");
            if (!File.Exists(py))
            {
                ctx.Log.WriteLine($"creating Python venv in {venv}");
                Run(OperatingSystem.IsWindows() ? "python" : "python3", ["-m", "venv", venv], ctx.Log);
            }
            foreach (var req in requirementFiles)
            {
                string hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(req)))[..16];
                string stamp = Path.Combine(venv, $".req-{Path.GetFileName(Path.GetDirectoryName(req))}-{hash}");
                if (File.Exists(stamp)) continue;
                ctx.Log.WriteLine($"installing {req} (first run downloads PyTorch, ~3 GB)");
                Run(py, ["-m", "pip", "install", "-q", "-r", req], ctx.Log);
                File.WriteAllText(stamp, DateTime.UtcNow.ToString("O"));
            }
            return py;
        }
    }

    /// <summary>Runs a process, streaming its output to <paramref name="log"/>; throws on a non-zero exit code.</summary>
    public static void Run(string exe, IEnumerable<string> args, TextWriter log, string? workDir = null)
    {
        var psi = new ProcessStartInfo(exe) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        if (workDir != null) psi.WorkingDirectory = workDir;
        foreach (var a in args) psi.ArgumentList.Add(a);
        psi.Environment["PYTHONUNBUFFERED"] = "1";
        using var p = Process.Start(psi) ?? throw new InvalidOperationException($"Cannot start {exe}.");
        var err = new StringBuilder();
        p.OutputDataReceived += (_, e) => { if (e.Data != null) lock (log) log.WriteLine(e.Data); };
        p.ErrorDataReceived += (_, e) => { if (e.Data != null) { lock (log) log.WriteLine(e.Data); lock (err) err.AppendLine(e.Data); } };
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        p.WaitForExit();
        if (p.ExitCode != 0)
            throw new InvalidOperationException($"{Path.GetFileName(exe)} {string.Join(' ', args)} failed with exit code {p.ExitCode}.");
    }
}
