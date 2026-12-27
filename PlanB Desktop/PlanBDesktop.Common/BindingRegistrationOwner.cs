// SPDX-License-Identifier: GPL-3.0-or-later
// SPDX-FileCopyrightText: Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.Linq;

namespace PlanBDesktop.Common
{
    internal interface IBindingHandle { bool Release(); }
    internal sealed class BindingRegistrationOwner : IDisposable
    {
        private readonly Func<BindingChord, Action, IBindingHandle> acquire;
        private readonly Dictionary<BindingChord, IBindingHandle> handles = new();
        private Dictionary<BindingChord, Action> current = new();
        private bool changing, stopped;
        internal int OwnedCount => handles.Count;
        internal IBindingHandle Find(BindingChord chord) => handles.GetValueOrDefault(chord);
        internal BindingChord? FailedChord { get; private set; }
        internal BindingRegistrationOwner(Func<BindingChord, Action, IBindingHandle> acquire) => this.acquire = acquire;
        private void Dispatch(BindingChord chord)
        {
            if (!stopped && !changing && current.TryGetValue(chord, out var callback)) callback();
        }
        private bool TryAcquire(BindingChord chord)
        {
            if (handles.ContainsKey(chord)) return true;
            IBindingHandle handle;
            try { handle = acquire(chord, () => Dispatch(chord)); }
            catch { FailedChord = chord; throw; }
            if (handle == null) { FailedChord = chord; return false; }
            handles.Add(chord, handle);
            return true;
        }
        private bool Release(BindingChord chord)
        {
            bool released;
            try { released = handles[chord].Release(); } catch { released = false; }
            if (!released) { FailedChord = chord; return false; }
            handles.Remove(chord); return true;
        }
        /// <summary>Applies a binding set atomically, allowing the caller to omit optional unavailable chords.</summary>
        internal void Apply(IReadOnlyDictionary<BindingChord, Action> desired, Func<BindingChord, bool> skipUnavailable = null)
        {
            ObjectDisposedException.ThrowIf(stopped, this);
            if (changing) throw new InvalidOperationException("hotkey-change-in-progress");
            changing = true; FailedChord = null;
            try
            {
                // Repair retained/missing desired chords. A removed or disabled
                // binding must remain removable even while its old chord is denied.
                var next = new Dictionary<BindingChord, Action>(desired);
                foreach (var chord in desired.Keys)
                {
                    if (TryAcquire(chord)) continue;
                    if (skipUnavailable?.Invoke(chord) != true) throw new InvalidOperationException("hotkey-registration-failed");
                    next.Remove(chord);
                    FailedChord = null;
                }
                foreach (var chord in handles.Keys.Where(key => !next.ContainsKey(key)).ToArray())
                    if (!Release(chord)) throw new InvalidOperationException("hotkey-release-failed");
                current = next;
            }
            catch
            {
                var originalFailure = FailedChord;
                bool failed = false;
                // Keep all ownership records, including failed cleanup, for a
                // later retry. Dormant extra handles never dispatch callbacks.
                foreach (var chord in current.Keys)
                {
                    bool restored = false;
                    for (int attempt = 0; attempt < 2 && !restored; attempt++)
                        try { restored = TryAcquire(chord); } catch { }
                    if (!restored) failed = true;
                }
                foreach (var chord in handles.Keys.Where(key => !current.ContainsKey(key)).ToArray())
                    try { if (!Release(chord)) failed = true; } catch { failed = true; }
                FailedChord = originalFailure;
                if (failed) throw new SettingsRollbackException();
                throw;
            }
            finally { changing = false; }
        }
        public void Dispose()
        {
            stopped = true; current.Clear();
            bool failed = false;
            foreach (var chord in handles.Keys.ToArray())
                try { if (!Release(chord)) failed = true; } catch { failed = true; }
            if (failed) throw new InvalidOperationException("hotkey-cleanup-failed");
        }
    }
}
