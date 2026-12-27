// SPDX-FileCopyrightText: Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later

using ManagedShell.Interop;
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using Screen = System.Windows.Forms.Screen;

namespace PlanBDesktop.MenuBarExtensions;

public partial class QuickConsole : Window
{
    private CancellationTokenSource session;
    private bool isClosing;

    public QuickConsole()
    {
        InitializeComponent();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { e.Handled = true; Dismiss(); }
        };
        Closed += (_, _) => StopListening();
    }

    /// <summary>Closes the console unless WPF is already closing it.</summary>
    internal void Dismiss()
    {
        if (!isClosing) Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        // Closing an active window can raise Deactivated and request another dismissal.
        isClosing = true;
        base.OnClosing(e);
        if (e.Cancel) isClosing = false;
    }

    internal void Open(FrameworkElement chip)
    {
        var point = chip.PointToScreen(new Point());
        var screen = Screen.FromPoint(new System.Drawing.Point((int)point.X, (int)point.Y));
        var bounds = ConsoleInput.Bounds(screen.WorkingArea);
        var handle = new WindowInteropHelper(this).EnsureHandle();
        NativeMethods.SetWindowPos(handle, IntPtr.Zero, bounds.X, bounds.Y, bounds.Width, bounds.Height,
            (int)NativeMethods.SetWindowPosFlags.SWP_NOZORDER | (int)NativeMethods.SetWindowPosFlags.SWP_NOACTIVATE);
        Show();
        Activate();
        Editor.Focus();
        if (SystemParameters.ClientAreaAnimation)
            Slide.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty,
                new DoubleAnimation(-ActualHeight, 0, TimeSpan.FromMilliseconds(145))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                    FillBehavior = FillBehavior.Stop
                });
        if (IsActive) _ = ListenAsync();
    }

    private void ToggleMicrophone(object sender, RoutedEventArgs e)
    {
        if (session == null) _ = ListenAsync();
        else StopListening();
        Editor.Focus();
    }

    internal void StopListening()
    {
        session?.Cancel();
        session = null;
        Mic.Content = "Mic off · Start dictation";
    }

    private async Task ListenAsync()
    {
        using var lifetime = new CancellationTokenSource();
        session = lifetime;
        var token = lifetime.Token;
        Mic.Content = "Starting microphone…";
        Mic.IsEnabled = true;
        var status = "Dictation unavailable · Retry";
        var alias = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Microsoft", "WindowsApps", "PlanB.Speech.exe");
        using var helper = new Process
        {
            StartInfo = new ProcessStartInfo(alias, "--listen")
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
                RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8
            }
        };
        try
        {
            if (!File.Exists(alias))
            {
                status = "Keyboard only · Speech helper missing";
                Mic.IsEnabled = false;
                return;
            }
            await Task.Run(helper.Start, token);
            try
            {
                // Windows redirected pipes can block in a synchronous read during silence.
                // Cancel our wait independently so the finally block can close stdin.
                while (await helper.StandardOutput.ReadLineAsync().WaitAsync(token) is string line)
                {
                    if (token.IsCancellationRequested) break;
                    if (line == "Listening") Mic.Content = "● Listening · Stop dictation";
                    else if (line == "NotReady") status = "Speech model missing · Retry";
                    else if (line.StartsWith("Text ", StringComparison.Ordinal) && IsActive)
                    {
                        var phrase = line[5..].Trim();
                        if (phrase.Length == 0) continue;
                        var start = Editor.SelectionStart;
                        var insert = ConsoleInput.Insert(Editor.Text, start, Editor.SelectionLength, phrase);
                        Editor.SelectedText = insert;
                        Editor.Select(start + insert.Length, 0);
                        var row = Editor.GetLineIndexFromCharacterIndex(Editor.CaretIndex);
                        if (row >= 0) Editor.ScrollToLine(row);
                    }
                }
            }
            finally
            {
                helper.StandardInput.Close();
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                try { await helper.WaitForExitAsync(timeout.Token); }
                catch (OperationCanceledException) { helper.Kill(); }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            status = "Microphone unavailable · Retry";
        }
        finally
        {
            if (session == lifetime)
            {
                session = null;
                Mic.Content = status;
            }
        }
    }
}
