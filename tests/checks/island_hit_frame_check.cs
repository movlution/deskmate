using System;
using System.Collections.Generic;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;

namespace Deskmate
{
    // A click on a bare pill renders by itself. If that render leaves the hit frame unpaired, the spare list goes
    // null and every later frame throws, so the island stops answering.
    static class IslandHitFrameCheck
    {
        const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

        public static string Run()
        {
            using (var isle = new Island())
            {
                typeof(Control).GetMethod("CreateHandle", Any).Invoke(isle, null);
                Call(isle, "CreateCanvas");
                RenderFrame(isle, "The first idle frame renders");

                var hits = (List<Hit>)Field(isle, "hits").GetValue(isle);
                hits.Clear();
                Field(isle, "pointerInside").SetValue(isle, true);
                var shell = (RectangleF)Field(isle, "shell").GetValue(isle);
                float scale = (float)Field(isle, "scale").GetValue(isle);
                var click = new MouseEventArgs(MouseButtons.Left, 1, (int)((shell.X + shell.Width / 2) * scale), (int)((shell.Y + shell.Height / 2) * scale), 0);
                Call(isle, "OnMouseDown", click);

                Require(Field(isle, "spareHits").GetValue(isle) != null, "A click on the bare pill must not null the spare hit list");
                RenderFrame(isle, "The frame after a click on the bare pill renders");
                RenderFrame(isle, "Frames keep rendering after that click");

                var compactFrame = (Rectangle)Field(isle, "frameRect").GetValue(isle);
                int compactHeight = (int)Field(isle, "canvasH").GetValue(isle);
                Field(isle, "canvasTall").SetValue(isle, true);
                Call(isle, "CreateCanvas");
                var tall = Field(isle, "canvas").GetValue(isle);
                Call(isle, "HoldTallCanvas");
                RenderFrame(isle, "Held tall canvas draws a compact frame");
                Require(ReferenceEquals(tall, Field(isle, "canvas").GetValue(isle)), "Holding keeps the same tall allocation");
                Require(((Rectangle)Field(isle, "frameRect").GetValue(isle)).Size == compactFrame.Size, "Holding does not enlarge the presented frame");

                Field(isle, "expanded").SetValue(isle, true);
                Call(isle, "GrowCanvas");
                Require(ReferenceEquals(tall, Field(isle, "canvas").GetValue(isle)), "Reopening reuses the held allocation");
                Field(isle, "expanded").SetValue(isle, false);
                Call(isle, "HoldTallCanvas");
                Call(isle, "ReleaseHeldCanvas");
                Require((int)Field(isle, "canvasH").GetValue(isle) == compactHeight, "Releasing returns to the compact allocation");
            }
            return "Island hit frames stay paired and a held tall canvas preserves the compact presentation";
        }

        // The same begin, render and abort that Island.Frame runs
        static void RenderFrame(Island isle, string what)
        {
            Call(isle, "BeginHitFrame");
            try { Call(isle, "Render", DateTime.UtcNow); }
            catch (Exception ex) { throw new InvalidOperationException(what + ": " + ex.Message); }
            finally { Call(isle, "AbortHitFrame"); }
        }

        static FieldInfo Field(Island isle, string name)
        {
            for (var t = typeof(Island); t != null; t = t.BaseType)
            {
                var f = t.GetField(name, Any | BindingFlags.DeclaredOnly);
                if (f != null) return f;
            }
            throw new MissingFieldException(name);
        }

        static void Call(Island isle, string name, params object[] args)
        {
            try { typeof(Island).GetMethod(name, Any | BindingFlags.DeclaredOnly).Invoke(isle, args); }
            catch (TargetInvocationException ex) { throw ex.InnerException; }
        }

        static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
