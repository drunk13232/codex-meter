using System;
using System.IO;
using System.IO.Compression;
using System.Diagnostics;
using System.Reflection;
using System.Windows.Forms;
using System.Threading;
[assembly: AssemblyTitle("Codex Meter")]
[assembly: AssemblyDescription("Local Codex usage dashboard")]
[assembly: AssemblyVersion("1.13.0.0")]
class Launcher {
    static bool Complete(string folder) {
        return File.Exists(Path.Combine(folder, "pythonw.exe")) &&
               File.Exists(Path.Combine(folder, "MeterOrb.exe")) &&
               File.Exists(Path.Combine(folder, "meter", "server.py"));
    }

    static void InstallRuntime(string tmp, string bundle) {
        // Windows may briefly hold a newly extracted file without delete
        // sharing. Retry only the atomic directory move, never extraction.
        for (int attempt = 0; ; attempt++) {
            try {
                Directory.Move(tmp, bundle);
                return;
            } catch (IOException ex) {
                if (Complete(bundle)) return; // another launcher finished first
                int code = ex.HResult & 65535;
                if (attempt >= 8 || (code != 5 && code != 32 && code != 33)) throw;
            }
            Thread.Sleep(Math.Min(400, 50 * (attempt + 1)));
        }
    }

    [STAThread]
    static int Main(string[] args) {
        try {
            string root = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
            string data = Environment.GetEnvironmentVariable("METER_DATA");
            if (String.IsNullOrWhiteSpace(data)) data = Path.Combine(root, ".meter");
            data = Path.GetFullPath(data);
            Directory.CreateDirectory(data);
            string bundle = Path.Combine(data, "runtime-__VERSION__");
            if (!Complete(bundle)) {
                string tmp = Path.Combine(data, "unpack-" + Guid.NewGuid().ToString("N"));
                using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip"))
                using (var zip = new ZipArchive(stream,ZipArchiveMode.Read)) {
                    zip.ExtractToDirectory(tmp);
                }
                InstallRuntime(tmp, bundle);
            }
            bool test = Array.IndexOf(args, "--headless") >= 0;
            var start = new ProcessStartInfo(Path.Combine(bundle,"pythonw.exe"),
                "-I -B -X utf8 meter/server.py" + (test ? " --headless" : ""));
            start.UseShellExecute = false;
            start.CreateNoWindow = true;
            start.WorkingDirectory = bundle;
            start.EnvironmentVariables["METER_DATA"] = data;
            using (var proc = Process.Start(start)) {
                proc.WaitForExit();
                if (proc.ExitCode != 0 && !test) {
                    MessageBox.Show("本地服务启动异常。请确认程序所在文件夹可写，再尝试重新启动。\n错误代码 " + proc.ExitCode, "Codex Meter");
                }
                return proc.ExitCode;
            }
        } catch (Exception ex) {
            if (Array.IndexOf(args, "--headless") < 0)
                MessageBox.Show("启动失败，请将程序放入可写文件夹后重试。\n" + ex.Message, "Codex Meter");
            return 1;
        }
    }
}
