#if UPDATE_FIXTURE
using System;
using System.IO;
using System.Reflection;
using System.Threading;

[assembly: AssemblyTitle("划知")]
[assembly: AssemblyProduct("划知 · 选区解释助手")]
#if initial
[assembly: AssemblyVersion("1.4.0.0")]
#else
[assembly: AssemblyVersion("1.5.0.0")]
#endif

namespace HuaZhi
{
    static class UpdateFixture
    {
        static int Main(string[] args)
        {
            if (args.Length > 0)
            {
                if (File.Exists("fail-start") || !UpdateInstaller.Resume(args)) return 2;
                using (var me=System.Diagnostics.Process.GetCurrentProcess()) File.WriteAllText("child-pid",me.Id.ToString());
                using (var done=EventWaitHandle.OpenExisting(File.ReadAllText("test-event"))) done.Set();
                return 0;
            }
            try { UpdateInstaller.Install(File.ReadAllBytes("candidate.bin"),new Version(1,5,0)); return 0; }
            catch (Exception) { return 1; }
        }
    }
}
#endif
