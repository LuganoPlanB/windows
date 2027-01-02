// SPDX-FileCopyrightText: Copyright (C) 2027 Denis Roio, Plan B foundation
// SPDX-License-Identifier: GPL-3.0-or-later

using PlanBDesktop.Common;
using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace PlanBDesktop;

/// <summary>Plays the optional desktop capture before Plan B creates shell windows.</summary>
internal static class StartupSplash
{
    private static readonly string Runtime = Path.Combine(AppContext.BaseDirectory, "FreeJ", "bin");

    /// <summary>Isolate native playback and discard the captured desktop even on timeout.</summary>
    internal static void TryShow()
    {
        string source = Path.Combine(AppContext.BaseDirectory, "splashscreen");
        if (!File.Exists(Path.Combine(Runtime, "freej.dll")) ||
            !File.Exists(Path.Combine(source, "Splash.ps1")) || !File.Exists(Path.Combine(source, "splash.js")))
            return;

        try
        {
            var work = Directory.CreateTempSubdirectory("PlanB-Splash-");
            try
            {
                foreach (string file in new[] { "Splash.ps1", "splash.js" })
                    File.Copy(Path.Combine(source, file), Path.Combine(work.FullName, file));

                string shell = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
                Run(shell, "-NoProfile -NonInteractive -File Splash.ps1 -Mode PrepareLive -ReducedQuality", work.FullName, 10);
                Run(Environment.ProcessPath!, "--freej-splash", work.FullName, 20);
            }
            finally { work.Delete(true); }
        }
        catch (Exception ex) { LifecycleRecovery.Current?.Record("splash skipped", ex.Message); }
    }

    /// <summary>Bound each stage so a stalled script cannot block the desktop.</summary>
    private static void Run(string program, string arguments, string directory, int seconds)
    {
        using var process = Process.Start(new ProcessStartInfo(program, arguments)
        {
            WorkingDirectory = directory, UseShellExecute = false, CreateNoWindow = true
        });
        if (!process.WaitForExit(seconds * 1000))
        {
            process.Kill(entireProcessTree: true);
            process.WaitForExit(1000);
            throw new TimeoutException(Path.GetFileName(program));
        }
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"{Path.GetFileName(program)} exited with {process.ExitCode}");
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
