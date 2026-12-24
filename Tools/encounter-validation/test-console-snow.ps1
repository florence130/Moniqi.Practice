param([Parameter(Mandatory)][string]$ConsolePath)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName WindowsBase, PresentationCore, PresentationFramework
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $ConsolePath).Path)
$snow = $assembly.GetType('Moniqi.Desktop.ChristmasSnow', $true)
$layer = [Activator]::CreateInstance($snow)
if ($layer.IsHitTestVisible -or $layer.Focusable) { throw 'Snow may intercept input.' }
$draw = $snow.GetMethod('DrawSnow', [Reflection.BindingFlags]'Static,NonPublic')
# Sample the actual WPF drawings for longer than the slowest particle's full trip.
# No real window, user preferences, system animation changes or clock delays.
Add-Type -ReferencedAssemblies @([Windows.Media.DrawingGroup].Assembly.Location, [Windows.Rect].Assembly.Location) -TypeDefinition @'
using System;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
public static class SnowPathCheck
{
    public static string Run(MethodInfo draw, double width, double height)
    {
        int frames = (int)Math.Ceiling((height + 24) / 15 * 20) + 2;
        Rect[] previous = null;
        int[] wraps = null;
        for (int f = 0; f < frames; f++)
        {
            var group = new DrawingGroup();
            using (var context = group.Open())
                draw.Invoke(null, new object[] { context, width, height, f / 20.0 });
            var items = group.Children;
            if (f == 0)
            {
                if (items.Count < 25 || items.Count > 120) throw new Exception("Invalid snow count.");
                previous = new Rect[items.Count];
                wraps = new int[items.Count];
            }
            if (items.Count != previous.Length) throw new Exception("Particle disappeared.");
            for (int i = 0; i < items.Count; i++)
            {
                Rect rect = items[i].Bounds, last = previous[i];
                if (rect.IsEmpty || rect.Left < 0 || rect.Right > width)
                    throw new Exception("Particle left the side of the window.");
                if (f > 0)
                {
                    double dy = rect.Top - last.Top;
                    if (dy < 0 && last.Top >= height && rect.Bottom <= 0) wraps[i]++;
                    else if (dy < 0.74 || dy > 1.61 || Math.Abs(rect.Left - last.Left) > 0.45)
                        throw new Exception("Interrupted path or premature wrap.");
                }
                previous[i] = rect;
            }
        }
        foreach (int n in wraps) if (n == 0) throw new Exception("Incomplete trip.");
        return String.Format("PASS {0} x {1}, {2} particles, {3} frames", width, height, wraps.Length, frames);
    }
}
'@
[SnowPathCheck]::Run($draw, 838, 578)
[SnowPathCheck]::Run($draw, 1158, 778)
[SnowPathCheck]::Run($draw, 1920, 1080)
