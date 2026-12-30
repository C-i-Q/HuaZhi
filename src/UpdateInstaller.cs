using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;

namespace HuaZhi
{
    // The two versions overlap only for the startup handshake. No installed updater or elevated helper.
    static class UpdateInstaller
    {
        const string SignalPrefix = @"Local\HuaZhi.Update.";

        // Wait on the process directly: no Exited callback can race with disposal after a failed launch.
        sealed class ExitSignal : WaitHandle
        {
            public ExitSignal(Process process)
            {
                SafeWaitHandle = new Microsoft.Win32.SafeHandles.SafeWaitHandle(process.Handle,false);
            }
        }

        public static void Install(byte[] program, Version offered)
        {
            var running = Assembly.GetEntryAssembly();
            string path = running.Location;
            string id = Guid.NewGuid().ToString("N");
            string stage = path + ".new-" + id;
            string backup = path + ".old-" + id;
            if (running.GetName().Name != "HuaZhi" || offered <= running.GetName().Version ||
                (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException();
            try
            {
                using (var file = new FileStream(stage,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                {
                    file.Write(program,0,program.Length);
                    file.Flush(true);
                }
                var candidate = AssemblyName.GetAssemblyName(stage);
                var info = FileVersionInfo.GetVersionInfo(stage);
                if (candidate.Name != "HuaZhi" || candidate.ProcessorArchitecture != ProcessorArchitecture.Amd64 ||
                    candidate.Version.ToString(3) != offered.ToString() || info.OriginalFilename != "HuaZhi.exe" ||
                    info.ProductName != FileVersionInfo.GetVersionInfo(path).ProductName) throw new InvalidDataException();

                using (var ready = new EventWaitHandle(false,EventResetMode.ManualReset,SignalPrefix+id))
                using (var self = Process.GetCurrentProcess())
                {
                    var start = new ProcessStartInfo(path,"--after-update " + self.Id + " " + id) {
                        UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(path)
                    };
                    File.Move(path,backup);
                    bool switched=false;
                    try
                    {
                        File.Move(stage,path);
                        switched=true;
                        using (var child = Process.Start(start))
                        using (var exited = new ExitSignal(child))
                        {
                            if (WaitHandle.WaitAny(new WaitHandle[]{ready,exited},10000) != 0 || child.HasExited)
                            {
                                if (!child.HasExited) { child.Kill(); child.WaitForExit(3000); }
                                throw new InvalidOperationException("新版启动失败，已恢复原版本。");
                            }
                        }
                    }
                    catch
                    {
                        if (switched) File.Move(path,stage);
                        File.Move(backup,path);
                        throw;
                    }
                }
            }
            finally
            {
                try { File.Delete(stage); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }

        // Run before the normal single-instance check. Never accept an executable or deletion path from arguments.
        public static bool Resume(string[] args)
        {
            int pid;
            Guid token;
            if (args.Length != 3 || args[0] != "--after-update" || !int.TryParse(args[1],out pid) ||
                !Guid.TryParseExact(args[2],"N",out token)) return false;
            string id = token.ToString("N");
            string path = Assembly.GetEntryAssembly().Location;
            string backup = path + ".old-" + id;
            try
            {
                using (var ready=EventWaitHandle.OpenExisting(SignalPrefix+id))
                using (var parent=Process.GetProcessById(pid))
                {
                    string source=parent.MainModule.FileName;
                    if ((!source.Equals(path,StringComparison.OrdinalIgnoreCase) && !source.Equals(backup,StringComparison.OrdinalIgnoreCase)) ||
                        !File.Exists(backup) || AssemblyName.GetAssemblyName(backup).Name != "HuaZhi") return false;
                    ready.Set();
                    if (!parent.WaitForExit(20000)) return false;
                }
            }
            catch (Exception) { return false; }
            try { File.Delete(backup); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            return true;
        }
    }
}
