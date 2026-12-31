using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

// Shared by launcher and toolbar. Never wait for EOF before enforcing the process deadline.
internal static class Host
{
    internal static readonly string Root = AppDomain.CurrentDomain.BaseDirectory;
    internal static string Here(string name) { return Path.Combine(Root, name); }
    internal static ProcessStartInfo StartInfo(string app, string args)
    {
        var si = new ProcessStartInfo(Here(app), args);
        si.WorkingDirectory = Root;
        si.UseShellExecute = false;
        si.CreateNoWindow = true;
        si.RedirectStandardOutput = si.RedirectStandardError = true;
        si.StandardOutputEncoding = si.StandardErrorEncoding = Encoding.UTF8;
        si.EnvironmentVariables["ADB"] = Here("adb.exe");
        return si;
    }

    internal static int Run(string args, int ms, out string result,
                            CancellationToken stop = default(CancellationToken), string input = null,
                            Stream binary = null)
    {
        result = "";
        if (stop.IsCancellationRequested) { result = "已取消"; return -3; }
        var si = StartInfo("adb.exe", args);
        si.RedirectStandardInput = input != null;
        using (var p = new Process { StartInfo = si })
        {
            bool started = false;
            CancellationTokenRegistration registration = default(CancellationTokenRegistration);
            try
            {
                var clock = Stopwatch.StartNew();
                started = p.Start();
                registration = stop.Register(delegate { try { if (!p.HasExited) p.Kill(); } catch { } });
                Task<string> stdout = binary == null ? p.StandardOutput.ReadToEndAsync() : null;
                Task data = stdout != null ? (Task)stdout : p.StandardOutput.BaseStream.CopyToAsync(binary);
                Task<string> stderr = p.StandardError.ReadToEndAsync();
                if (input != null) { p.StandardInput.WriteLine(input); p.StandardInput.Close(); }
                while (!p.WaitForExit(50))
                {
                    if (stop.IsCancellationRequested || clock.ElapsedMilliseconds >= ms)
                    {
                        try { p.Kill(); p.WaitForExit(300); } catch { }
                        result = stop.IsCancellationRequested ? "已取消" : "ADB 超时，请检查手机连接";
                        return stop.IsCancellationRequested ? -3 : -1;
                    }
                }
                stop.ThrowIfCancellationRequested();
                // A child may still own a pipe handle after the client exits.
                if (!Task.WaitAll(new Task[] { data, stderr }, Math.Max(0, ms - (int)clock.ElapsedMilliseconds), stop))
                { result = "ADB 输出超时"; return -1; }
                result = (stdout == null ? "" : stdout.Result) + stderr.Result;
                return p.ExitCode;
            }
            catch (OperationCanceledException) { result = "已取消"; return -3; }
            catch (Exception ex) { result = ex.Message; return -2; }
            finally { registration.Dispose(); if (started) try { if (!p.HasExited) p.Kill(); } catch { } }
        }
    }
}
