// SPDX-FileCopyrightText: Copyright (C) 2027 Denis Roio, Plan B foundation
// SPDX-License-Identifier: GPL-3.0-or-later

using PlanBDesktop.Common;
using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace PlanBDesktop;

/// <summary>Plays the optional desktop capture before Plan B creates shell windows.</summary>
internal static class StartupSplash
{
    private static readonly string Runtime = Path.Combine(AppContext.BaseDirectory, "FreeJ", "bin");

    /// <summary>Isolate native playback and discard the captured desktop even on timeout.</summary>
    internal static void TryShow()
    {
        string show = Path.Combine(AppContext.BaseDirectory, "splashscreen", "splash.js");
        if (!File.Exists(Path.Combine(Runtime, "freej.dll")) || !File.Exists(show))
        {
            LifecycleRecovery.Current?.Record("splash skipped", "FreeJ runtime or splash.js missing");
            return;
        }

        try
        {
            var work = Directory.CreateTempSubdirectory("PlanB-Splash-");
            try
            {
                LifecycleRecovery.Current?.Record("splash", "preparing");
                Prepare(show, work.FullName);
                LifecycleRecovery.Current?.Record("splash", "playing");
                RunPlayer(work.FullName);
                LifecycleRecovery.Current?.Record("splash", "finished");
            }
            finally { work.Delete(true); }
        }
        catch (Exception ex) { LifecycleRecovery.Current?.Record("splash skipped", ex.Message); }
    }

    /// <summary>Capture the primary display and prepare a smaller copy for the Sobel filter.</summary>
    private static void Prepare(string show, string directory)
    {
        var bounds = Screen.PrimaryScreen.Bounds;
        using var desktop = new Bitmap(bounds.Width, bounds.Height);
        using (var graphics = Graphics.FromImage(desktop))
            graphics.CopyFromScreen(bounds.Location, Point.Empty, bounds.Size);
        desktop.Save(Path.Combine(directory, "desktop.png"), ImageFormat.Png);

        // The frei0r filter needs multiples of eight. Limit the long edge to 384 pixels.
        double scale = Math.Min(1, 384.0 / Math.Max(bounds.Width, bounds.Height));
        int Aligned(int pixels) => 8 * Math.Max(1, (int)Math.Round(pixels * scale / 8));
        using var analysis = new Bitmap(desktop, Aligned(bounds.Width), Aligned(bounds.Height));
        analysis.Save(Path.Combine(directory, "analysis.png"), ImageFormat.Png);

        const string settings = "const fps=30, live=1, draft=1, showFps=0;\n";
        File.WriteAllText(Path.Combine(directory, "live.js"), settings + File.ReadAllText(show));
    }

    /// <summary>Keep a stalled native player from blocking desktop startup.</summary>
    private static void RunPlayer(string directory)
    {
        using var process = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--freej-splash")
        {
            WorkingDirectory = directory, UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true
        });
        var error = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(20_000))
        {
            process.Kill(entireProcessTree: true);
            process.WaitForExit(1000);
            throw new TimeoutException("FreeJ playback exceeded 20 seconds");
        }
        if (process.ExitCode != 0)
        {
            string detail = error.Wait(500) ? error.Result.Trim() : "";
            throw new InvalidOperationException($"FreeJ exited with {process.ExitCode}: {detail}");
        }
    }

    /// <summary>FreeJ owns the main thread and SDL event loop until the show ends.</summary>
    internal static int Play()
    {
        try
        {
            NativeLibrary.Load(Path.Combine(Runtime, "freej.dll"), typeof(StartupSplash).Assembly,
                DllImportSearchPath.UseDllDirectoryForDependencies | DllImportSearchPath.System32);
            const uint SDL_INIT_VIDEO = 0x20;
            if (SDL_Init(SDL_INIT_VIDEO) == 0 || SDL_AddEventWatch(Watch, 0) == 0)
                return 1;

            try
            {
                if (freej_play("live.js") >= 0) return 0;
                Console.Error.WriteLine(Marshal.PtrToStringUTF8(freej_error()));
                return 1;
            }
            finally { freej_shutdown(); SDL_Quit(); }
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

    // Keep the delegate rooted for the lifetime of the SDL event loop.
    private static readonly EventFilter Watch = Fullscreen;
    private delegate byte EventFilter(nint data, nint evt);

    /// <summary>Use SDL desktop fullscreen without changing the monitor resolution.</summary>
    private static byte Fullscreen(nint data, nint evt)
    {
        const int SDL_EVENT_WINDOW_SHOWN = 0x202;
        const int SDL_EVENT_WINDOW_RESIZED = 0x206;
        // FreeJ resizes the initial window to match the first layer.
        if (Marshal.ReadInt32(evt) is SDL_EVENT_WINDOW_SHOWN or SDL_EVENT_WINDOW_RESIZED)
            SDL_SetWindowFullscreen(SDL_GetWindowFromEvent(evt), 1);
        return 1;
    }

    [DllImport("SDL3.dll")] private static extern byte SDL_Init(uint flags);
    [DllImport("SDL3.dll")] private static extern byte SDL_AddEventWatch(EventFilter filter, nint data);
    [DllImport("SDL3.dll")] private static extern nint SDL_GetWindowFromEvent(nint evt);
    [DllImport("SDL3.dll")] private static extern byte SDL_SetWindowFullscreen(nint window, byte fullscreen);
    [DllImport("SDL3.dll")] private static extern void SDL_Quit();
    [DllImport("freej.dll")] private static extern int freej_play([MarshalAs(UnmanagedType.LPUTF8Str)] string script);
    [DllImport("freej.dll")] private static extern nint freej_error();
    [DllImport("freej.dll")] private static extern int freej_shutdown();
}
