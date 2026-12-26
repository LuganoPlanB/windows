// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using ManagedShell.Common.Helpers;
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace PlanBDesktop.MenuBarExtensions
{
    public partial class Volume : UserControl
    {
        private bool _isLoaded;
        private DispatcherTimer _volumeIconTimer;

        public Volume()
        {
            InitializeComponent();
        }

        private void VolumeIcon_Tick()
        {
            bool muted = VolumeHelper.IsVolumeMuted();
            double level = VolumeHelper.GetMasterVolume();
            string resource = muted ? "VolumeMuteIcon" : level <= 0 ? "VolumeOffIcon" :
                level < 0.5 ? "VolumeLowIcon" : "VolumeIcon";
            imgOpenVolume.Fallback = FindResource(resource) as ImageSource;
            imgOpenVolume.Asset = muted || level <= 0 ? null : "speaker";
        }

        private void miOpenVolume_Click(object sender, RoutedEventArgs e)
        {
            ShellHelper.StartProcess("sndvol.exe", "-f " + (int)(((ushort)(System.Windows.Forms.Cursor.Position.X / DpiHelper.DpiScaleAdjustment)) | (uint)((int)ActualHeight << 16)));
        }

        private void miOpenSoundSettings_Click(object sender, RoutedEventArgs e)
        {
            ShellHelper.StartProcess("mmsys.cpl");
        }

        private void miOpenVolumeMixer_Click(object sender, RoutedEventArgs e)
        {
            ShellHelper.StartProcess("sndvol.exe", "-T " + (int)(((ushort)(System.Windows.Forms.Cursor.Position.X / DpiHelper.DpiScaleAdjustment)) | (uint)((int)ActualHeight << 16)));
        }

        private void UserControl_Loaded(object sender, RoutedEventArgs e)
        {
            if (_isLoaded)
            {
                return;
            }

            VolumeIcon_Tick();

            _volumeIconTimer = new DispatcherTimer(new TimeSpan(0, 0, 0, 2), DispatcherPriority.Background, delegate
            {
                VolumeIcon_Tick();
            }, Dispatcher);

            _isLoaded = true;
        }

        private void UserControl_Unloaded(object sender, RoutedEventArgs e)
        {
            if (!_isLoaded)
            {
                return;
            }

            _volumeIconTimer?.Stop();
            _volumeIconTimer = null;

            _isLoaded = false;
        }
    }
}
