using System;
using System.Collections.Generic;
using System.Reflection;

namespace HuaZhi
{
    static partial class Checks
    {
        static void Equal<T>(T expected, T actual)
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
                throw new Exception("Unexpected result"); // Do not print payloads / credentials.
        }

        static void Throws<T>(Action action) where T : Exception
        {
            try { action(); }
            catch (T) { return; }
            throw new Exception("Expected " + typeof(T).Name);
        }

        [STAThread]
        public static int Main(string[] args)
        {
            int count = 0, failures = 0;
            foreach (MethodInfo method in typeof(Checks).GetMethods(BindingFlags.NonPublic | BindingFlags.Static))
            {
                if (args.Length == 0 ? !method.Name.StartsWith("Test", StringComparison.Ordinal) : method.Name != args[0]) continue;
                try
                {
                    method.Invoke(null, args.Length > 1 ? new object[] { args[1] } : null);
                    Console.WriteLine("PASS " + method.Name);
                }
                catch (TargetInvocationException ex)
                {
                    Exception cause = ex.GetBaseException();
                    if (cause is ChatError) Console.Error.WriteLine(cause.Message);
                    Console.Error.WriteLine("FAIL " + method.Name + ": " + cause.GetType().Name + " " + cause.StackTrace);
                    failures++;
                }
                count++;
            }
            Console.WriteLine("{0}/{1} passed", count - failures, count);
            return failures == 0 && count > 0 ? 0 : 1;
        }
    }
}
