using System.Text;
using SubDub;
using SubDub.Engines;

Console.OutputEncoding = Encoding.UTF8;
using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); Console.WriteLine("\nĐang dừng..."); };

Options o;
try
{
    o = Options.Parse(args);
}
catch (Exception ex)
{
    Console.Error.WriteLine(ex.Message);
    Console.Error.WriteLine("Chạy subdub --help để xem hướng dẫn.");
    return 2;
}

if (o.Help || args.Length == 0)
{
    Console.WriteLine(Options.HelpText);
    return 0;
}

try
{
    if (o.ListVoices)
    {
        foreach (var v in await EdgeTtsEngine.ListVoicesAsync(o.ListVoicesFilter, o.EdgeVersion, cts.Token))
            Console.WriteLine($"{v.Name,-42} {v.Locale,-12} {v.Gender}");
        return 0;
    }

    bool progressLine = false;
    var progress = new SyncProgress<DubProgress>(p =>
    {
        if (p.Stage != DubStage.Synthesizing) return;
        Console.Write($"\r  Đã xong {p.Done}/{p.Total} câu   ");
        progressLine = true;
    });
    void Log(string s)
    {
        lock (progress)
        {
            if (progressLine) { Console.WriteLine(); progressLine = false; }
            Console.WriteLine(s);
        }
    }
    var result = await new DubPipeline(o, Log, progress).RunAsync(cts.Token);
    return result.Failed > 0 ? 1 : 0;
}
catch (OperationCanceledException)
{
    Console.Error.WriteLine("Đã hủy.");
    return 130;
}
catch (Exception ex)
{
    Console.Error.WriteLine($"Lỗi: {ex.Message}");
    return 1;
}

/// <summary>Gọi callback ngay trên luồng báo cáo (Progress&lt;T&gt; chuẩn đẩy qua thread pool nên in lộn thứ tự).</summary>
sealed class SyncProgress<T>(Action<T> action) : IProgress<T>
{
    private readonly Lock _lock = new();
    public void Report(T value) { lock (_lock) action(value); }
}
