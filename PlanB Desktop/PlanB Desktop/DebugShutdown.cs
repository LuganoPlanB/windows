// SPDX-License-Identifier: GPL-3.0-or-later
// SPDX-FileCopyrightText: Copyright (C) 2026-2027 Denis Roio, Plan B foundation

#if DEBUG
using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Threading;
using System.Threading.Tasks;
using PlanBDesktop.Application.Interfaces;
using ApplicationIdentity = PlanBDesktop.Common.ApplicationIdentity;

namespace PlanBDesktop
{
    /// <summary>Lets a developer stop the running Debug build before replacing its files.</summary>
    internal static class DebugShutdown
    {
        private static string PipeName
        {
            get
            {
                using var process = Process.GetCurrentProcess();
                return $"{ApplicationIdentity.Id}-debug-quit-{process.SessionId}";
            }
        }

        /// <summary>Listens for a quit request while the desktop is running.</summary>
        public static int Run(IPlanBApplication app)
        {
            using var pipe = new NamedPipeServerStream(PipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            using var cancellation = new CancellationTokenSource();
            Task listener = ListenAsync(pipe, app, cancellation.Token);
            try { return app.Run(); }
            finally
            {
                cancellation.Cancel();
                listener.GetAwaiter().GetResult();
            }
        }

        private static async Task ListenAsync(NamedPipeServerStream pipe, IPlanBApplication app, CancellationToken cancellation)
        {
            var processId = BitConverter.GetBytes(Environment.ProcessId);
            var acknowledgement = new byte[1];
            try
            {
                while (!cancellation.IsCancellationRequested)
                {
                    await pipe.WaitForConnectionAsync(cancellation).ConfigureAwait(false);
                    using var requestTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
                    requestTimeout.CancelAfter(TimeSpan.FromSeconds(2));
                    try
                    {
                        await pipe.WriteAsync(processId, requestTimeout.Token).ConfigureAwait(false);
                        if (await pipe.ReadAsync(acknowledgement, requestTimeout.Token).ConfigureAwait(false) == 1
                            && acknowledgement[0] == 1)
                            app.ExitPlanB();
                    }
                    catch (IOException) { /* A disconnected client can retry. */ }
                    catch (OperationCanceledException) when (requestTimeout.IsCancellationRequested) { }
                    finally { pipe.Disconnect(); }
                }
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        }

        /// <summary>Requests normal shutdown and waits until Windows releases the running executable.</summary>
        public static int Request()
        {
            try { return RequestAsync().GetAwaiter().GetResult(); }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or InvalidOperationException
                or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
            {
                Trace.TraceWarning($"Could not stop the Debug build: {ex.Message}");
                return 1;
            }
        }

        private static async Task<int> RequestAsync()
        {
            using var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            try { await pipe.ConnectAsync(1000).ConfigureAwait(false); }
            catch (TimeoutException) { return 0; }

            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var processId = new byte[sizeof(int)];
            await pipe.ReadExactlyAsync(processId, deadline.Token).ConfigureAwait(false);
            Process process;
            try { process = Process.GetProcessById(BitConverter.ToInt32(processId)); }
            catch (ArgumentException) { return 0; }

            using (process)
            {
                // Open the process handle before acknowledging, since the server can exit immediately.
                if (process.HasExited)
                    return 0;
                _ = process.SafeHandle;
                await pipe.WriteAsync(new byte[] { 1 }, deadline.Token).ConfigureAwait(false);
                await process.WaitForExitAsync(deadline.Token).ConfigureAwait(false);
                return process.ExitCode == 0 ? 0 : 1;
            }
        }
    }
}
#endif
