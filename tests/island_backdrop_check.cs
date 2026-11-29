using System;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;

namespace Deskmate
{
    // The panel's cover wash is baked off-thread. A new cover must not blank it while the next bake runs,
    // and a bake dropped because the panel closed must not stop the next open from baking again.
    static class IslandBackdropCheck
    {
        const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

        public static string Run()
        {
            using (var first = Cover(Color.Crimson))
            using (var second = Cover(Color.SteelBlue))
            {
                using (var isle = Open(first))
                {
                    using (var stale = Cover(Color.Black))
                    {
                        Field("blurCache").SetValue(isle, stale);
                        Field("blurSource").SetValue(isle, second);
                        Field("blurKey").SetValue(isle, "old");
                        Require(ReferenceEquals(Call(isle, "BackdropFor"), stale), "A new cover must keep showing the previous backdrop while it bakes");
                        Field("blurCache").SetValue(isle, null);
                    }
                }

                using (var isle = Open(second))
                {
                    // The panel is not showing, so the finished bake is dropped
                    Call(isle, "BackdropFor");
                    var deadline = DateTime.UtcNow.AddSeconds(10);
                    while ((bool)Field("backdropBaking").GetValue(isle) && DateTime.UtcNow < deadline)
                    {
                        Application.DoEvents();
                        System.Threading.Thread.Sleep(5);
                    }
                    Require(!(bool)Field("backdropBaking").GetValue(isle), "The bake must finish");
                    Call(isle, "BackdropFor");
                    Require((bool)Field("backdropBaking").GetValue(isle), "A dropped bake must not stop the next open from baking again");
                }
            }
            return "Island backdrop holds the previous bake and bakes again after a dropped one";
        }

        static Island Open(Bitmap cover)
        {
            var isle = new Island();
            typeof(Control).GetMethod("CreateHandle", Any).Invoke(isle, null);
            Call(isle, "CreateCanvas");
            var info = new MediaInfo { Present = true, Playing = true, Title = "t", Artist = "a", Key = "k", Cover = cover };
            Field("mediaInfo").SetValue(isle, info);
            return isle;
        }

        static Bitmap Cover(Color c)
        {
            var b = new Bitmap(64, 64);
            using (var g = Graphics.FromImage(b)) g.Clear(c);
            return b;
        }

        static FieldInfo Field(string name)
        {
            for (var t = typeof(Island); t != null; t = t.BaseType)
            {
                var f = t.GetField(name, Any | BindingFlags.DeclaredOnly);
                if (f != null) return f;
            }
            throw new MissingFieldException(name);
        }

        static object Call(Island isle, string name, params object[] args)
        {
            try { return typeof(Island).GetMethod(name, Any | BindingFlags.DeclaredOnly).Invoke(isle, args); }
            catch (TargetInvocationException ex) { throw ex.InnerException; }
        }

        static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
