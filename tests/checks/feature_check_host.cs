using System;
using System.Reflection;

namespace Deskmate
{
    static class FeatureCheckHost
    {
        internal static int Run(string[] args)
        {
            if (args.Length != 2 || !Settings.TestMode)
            {
                Console.Error.WriteLine("Feature checks require a check name and an isolated DESKMATE_DIR.");
                return 2;
            }

            try
            {
                var type = typeof(FeatureCheckHost).Assembly.GetType("Deskmate." + args[1], true);
                var run = type.GetMethod("Run", BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
                if (run == null || (run.ReturnType != typeof(string) && run.ReturnType != typeof(void)))
                    throw new InvalidOperationException("Missing static Run() on " + type.FullName);
                if (run.Invoke(null, null) is string output) Console.WriteLine(output);
                return 0;
            }
            catch (TargetInvocationException ex)
            {
                Console.Error.WriteLine(ex.InnerException ?? ex);
                return 1;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex);
                return 1;
            }
        }
    }
}
