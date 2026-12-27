// SPDX-License-Identifier: GPL-3.0-or-later
// SPDX-FileCopyrightText: Copyright (C) 2026-2027 Denis Roio, Plan B foundation

using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace PlanBDesktop.Infrastructure.Services
{
    /// <summary>Reads the connected Wi-Fi SSID using the Windows Runtime connectivity API.</summary>
    public static class WindowsWifiConnection
    {
        /// <summary>Returns the current Wi-Fi SSID, or null when Windows has none to report.</summary>
        public static string GetConnectedSsid()
        {
            int initialized = RoInitialize(Thread.CurrentThread.GetApartmentState() == ApartmentState.STA ? 0u : 1u);
            if (initialized < 0) return null;

            IntPtr className = IntPtr.Zero;
            INetworkInformationStatics factory = null;
            IConnectionProfile preferred = null;
            IConnectionProfiles profiles = null;
            try
            {
                const string runtimeClass = "Windows.Networking.Connectivity.NetworkInformation";
                WindowsCreateString(runtimeClass, (uint)runtimeClass.Length, out className);
                RoGetActivationFactory(className, typeof(INetworkInformationStatics).GUID, out factory);
                factory.GetInternetConnectionProfile(out preferred);
                string ssid = ReadSsid(preferred);
                if (!string.IsNullOrEmpty(ssid)) return ssid;

                // Wi-Fi can be connected while Ethernet or a VPN is the preferred connection.
                factory.GetConnectionProfiles(out profiles);
                profiles.GetSize(out uint count);
                for (uint index = 0; index < count; index++)
                {
                    profiles.GetAt(index, out var profile);
                    try
                    {
                        ssid = ReadSsid(profile);
                        if (!string.IsNullOrEmpty(ssid)) return ssid;
                    }
                    finally
                    {
                        Release(profile);
                    }
                }

                return null;
            }
            catch (Exception ex) when (ex is COMException or UnauthorizedAccessException)
            {
                return null;
            }
            finally
            {
                Release(profiles);
                Release(preferred);
                Release(factory);
                WindowsDeleteString(className);
                RoUninitialize();
            }
        }

        private static string ReadSsid(IConnectionProfile profile)
        {
            if (profile is not IConnectionProfile2 wireless) return null;
            wireless.GetIsWlanConnectionProfile(out byte isWlan);
            if (isWlan == 0) return null;
            profile.GetNetworkConnectivityLevel(out int connectivity);
            if (connectivity == 0) return null;

            IWlanConnectionProfileDetails details = null;
            IntPtr ssid = IntPtr.Zero;
            try
            {
                wireless.GetWlanConnectionProfileDetails(out details);
                if (details == null) return null;
                details.GetConnectedSsid(out ssid);
                return Marshal.PtrToStringUni(WindowsGetStringRawBuffer(ssid, out uint length), checked((int)length));
            }
            finally
            {
                WindowsDeleteString(ssid);
                Release(details);
            }
        }

        private static void Release(object value)
        {
            if (value != null) Marshal.ReleaseComObject(value);
        }

        // The three IInspectable slots follow IUnknown in the Windows SDK ABI.
        [ComImport, Guid("5074f851-950d-4165-9c15-365619481eea"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface INetworkInformationStatics
        {
            void GetIids(out uint count, out IntPtr iids);
            void GetRuntimeClassName(out IntPtr name);
            void GetTrustLevel(out int level);
            void GetConnectionProfiles(out IConnectionProfiles value);
            void GetInternetConnectionProfile(out IConnectionProfile value);
        }

        [ComImport, Guid("6db1b492-3852-5df8-a29d-6944002f58d4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IConnectionProfiles
        {
            void GetIids(out uint count, out IntPtr iids);
            void GetRuntimeClassName(out IntPtr name);
            void GetTrustLevel(out int level);
            void GetAt(uint index, out IConnectionProfile value);
            void GetSize(out uint value);
        }

        [ComImport, Guid("71ba143c-598e-49d0-84eb-8febaedcc195"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IConnectionProfile
        {
            void GetIids(out uint count, out IntPtr iids);
            void GetRuntimeClassName(out IntPtr name);
            void GetTrustLevel(out int level);
            void GetProfileName(out IntPtr value);
            void GetNetworkConnectivityLevel(out int value);
        }

        [ComImport, Guid("e2045145-4c9f-400c-9150-7ec7d6e2888a"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IConnectionProfile2
        {
            void GetIids(out uint count, out IntPtr iids);
            void GetRuntimeClassName(out IntPtr name);
            void GetTrustLevel(out int level);
            void GetIsWwanConnectionProfile(out byte value);
            void GetIsWlanConnectionProfile(out byte value);
            void GetWwanConnectionProfileDetails(out IntPtr value);
            void GetWlanConnectionProfileDetails(out IWlanConnectionProfileDetails value);
        }

        [ComImport, Guid("562098cb-b35a-4bf1-a884-b7557e88ff86"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IWlanConnectionProfileDetails
        {
            void GetIids(out uint count, out IntPtr iids);
            void GetRuntimeClassName(out IntPtr name);
            void GetTrustLevel(out int level);
            void GetConnectedSsid(out IntPtr value);
        }

        [DllImport("combase.dll")] private static extern int RoInitialize(uint type);
        [DllImport("combase.dll")] private static extern void RoUninitialize();
        [DllImport("combase.dll", PreserveSig = false)] private static extern void RoGetActivationFactory(IntPtr className, [In, MarshalAs(UnmanagedType.LPStruct)] Guid iid, out INetworkInformationStatics factory);
        [DllImport("combase.dll", CharSet = CharSet.Unicode, ExactSpelling = true, PreserveSig = false)] private static extern void WindowsCreateString(string value, uint length, out IntPtr result);
        [DllImport("combase.dll")] private static extern int WindowsDeleteString(IntPtr value);
        [DllImport("combase.dll")] private static extern IntPtr WindowsGetStringRawBuffer(IntPtr value, out uint length);
    }
}
