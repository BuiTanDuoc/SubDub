using System.Diagnostics;
using System.Text;

namespace SubDub;

public sealed record ProcessResult(int ExitCode, byte[] Stdout, string Stderr);

public static class ProcessRunner
{
    /// <summary>Chạy tiến trình, truyền tham số qua ArgumentList (an toàn với ký tự đặc biệt).</summary>
    public static async Task<ProcessResult> RunAsync(string exe, IEnumerable<string> args,
        string? stdin = null, CancellationToken ct = default)
    {
        var psi = new ProcessStartInfo(exe)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = stdin is not null,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardErrorEncoding = Encoding.UTF8,
        };
        if (stdin is not null) psi.StandardInputEncoding = new UTF8Encoding(false);
        foreach (var a in args) psi.ArgumentList.Add(a);

        using var p = new Process { StartInfo = psi };
        try
        {
            p.Start();
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            throw new InvalidOperationException($"Không chạy được '{exe}'. Kiểm tra đã cài và có trong PATH. ({ex.Message})");
        }

        using var stdout = new MemoryStream();
        var outTask = p.StandardOutput.BaseStream.CopyToAsync(stdout, ct);
        var errTask = p.StandardError.ReadToEndAsync(ct);

        if (stdin is not null)
        {
            await p.StandardInput.WriteAsync(stdin);
            p.StandardInput.Close();
        }

        try
        {
            await p.WaitForExitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            try { p.Kill(true); } catch { /* ignore */ }
            throw;
        }
        await outTask;
        var err = await errTask;
        return new ProcessResult(p.ExitCode, stdout.ToArray(), err);
    }

    public static async Task<ProcessResult> RunCheckedAsync(string exe, IEnumerable<string> args,
        string? stdin = null, CancellationToken ct = default)
    {
        var list = args.ToList();
        var r = await RunAsync(exe, list, stdin, ct);
        if (r.ExitCode != 0)
        {
            var tail = r.Stderr.Length > 1500 ? r.Stderr[^1500..] : r.Stderr;
            throw new InvalidOperationException($"{Path.GetFileName(exe)} lỗi (mã {r.ExitCode}):\n{tail.Trim()}");
        }
        return r;
    }
}
