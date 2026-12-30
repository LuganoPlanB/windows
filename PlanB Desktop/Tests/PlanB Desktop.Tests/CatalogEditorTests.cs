// SPDX-License-Identifier: GPL-3.0-or-later
// SPDX-FileCopyrightText: Copyright (C) 2026-2027 Denis Roio, Plan B foundation

using System;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;
using PlanBDesktop.AppGrabber;
using Xunit;

namespace PlanBDesktop.Tests
{
    public sealed class CatalogEditorTests
    {
        private const string Win32 = "<Application AskAlwaysAdmin='True' AlwaysAdmin='True' AllowRunAsAdmin='True'><Name>Editor</Name><Path>Z:\\Editor.lnk</Path><Target>Z:\\Editor.exe --synthetic</Target></Application>";
        private const string Store = "<Application AllowRunAsAdmin='False'><Name>Draw</Name><Path>appx:Example.Draw!App</Path><Target>Example.Draw!App</Target></Application>";
        private const string Imported = "<CategoryList><Category Name='Quick Launch' Type='3' ShowInMenu='False'>" + Win32 + Win32 + Store +
            "</Category><Category Name='Uncategorized' Type='2'/><Category Name='Hidden' ShowInMenu='False'>" + Win32 + Store +
            "</Category><Category Name='Other'/></CategoryList>";

        private static void Run(Action<string, CategoryList> test)
        {
            Exception failure = null;
            var thread = new Thread(() =>
            {
                string root = Path.Combine(Path.GetTempPath(), "CatalogEditor-" + Guid.NewGuid());
                Directory.CreateDirectory(root);
                string path = Path.Combine(root, "PlanBAppConfig.xml");
                try
                {
                    File.WriteAllText(path, Imported);
                    test(path, CategoryList.Deserialize(path));
                }
                catch (Exception ex) { failure = ex; }
                finally { Directory.Delete(root, true); }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "STA timed out.");
            if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
        }

        [Fact]
        public void PinsPreserveImportedDuplicatesAndReorderUnpinWithoutChangingPrograms() => Run((path, list) =>
        {
            int saves = 0;
            var editor = new CatalogEditor(list, () => { saves++; list.Serialize(path); });
            var pins = list.GetSpecialCategory(AppCategoryType.QuickLaunch);
            Assert.Equal(3, pins.Count);
            Assert.False(editor.Pin(list.GetCategory("Hidden")[0]));
            Assert.True(editor.ReorderPin(pins[2], 0));
            Assert.True(editor.Unpin(pins[0]));
            Assert.True(editor.Pin(list.GetCategory("Hidden")[1], 0));
            Assert.Equal(3, saves);
            Assert.Equal(2, list.FlatList.Count);
            var again = CategoryList.Deserialize(path).GetSpecialCategory(AppCategoryType.QuickLaunch);
            Assert.Equal(pins.Select(a => a.Target), again.Select(a => a.Target));
            Assert.True(again[1].AskAlwaysAdmin);
            Assert.True(again[1].AlwaysAdmin);
        });

        [Fact]
        public void PinningPackagedDesktopWindowRetainsItsActivationId() => Run((path, _) =>
        {
            const string id = "Microsoft.WindowsTerminal_8wekyb3d8bbwe!App";
            using var catalog = new AppGrabberService(path);
            using var quickLaunch = new QuickLaunchManager(catalog, new PlanBDesktop.Common.Settings());
            var processAppId = QuickLaunchManager.GetWindowApplicationId(null, () => id);
            quickLaunch.AddWindowToQuickLaunch(processAppId, @"C:\Program Files\WindowsApps\WindowsTerminal\WindowsTerminal.exe",
                false, registeredId =>
                {
                    Assert.Equal(id, registeredId);
                    return new ApplicationInfo { Name = "Terminal", Path = "appx:" + id, Target = id, AllowRunAsAdmin = true };
                });

            var pin = Assert.Single(CategoryList.Deserialize(path).GetSpecialCategory(AppCategoryType.QuickLaunch)
                .Where(app => app.Target == id));
            Assert.True(pin.IsStoreApp);
            Assert.True(catalog.LaunchProgramWithOutcome(pin, (_, _, _) => throw new InvalidOperationException("Tried a file launch"),
                aumid => { Assert.Equal(id, aumid); return true; }, () => throw new InvalidOperationException("Activation failed")));
        });

        [Fact]
        public void BatchAddsUseLegacyDuplicateRulesAndOneSave() => Run((path, list) =>
        {
            int saves = 0;
            var editor = new CatalogEditor(list, () => saves++);
            var one = new ApplicationInfo { Name = "One", Path = "Z:\\one.exe", Target = "Z:\\one.exe" };
            var two = new ApplicationInfo { Name = "Two", Path = "appx:Example.Two!App", Target = "Example.Two!App" };
            Assert.True(editor.PinRange(new[] { one, one, two, null }, 0));
            Assert.Equal(1, saves);
            Assert.Equal(new[] { "One", "Two" }, list.GetSpecialCategory(AppCategoryType.QuickLaunch).Take(2).Select(a => a.Name));
            Assert.False(editor.PinRange(new[] { one, two }));
            Assert.Equal(1, saves);
        });

        [Fact]
        public void RejectedAndNoopOperationsNeverSaveOrChangeOriginalBytes() => Run((path, list) =>
        {
            int saves = 0;
            var editor = new CatalogEditor(list, () => saves++);
            var legacyApp = list.GetCategory("Hidden")[0];
            var pin = list.GetSpecialCategory(AppCategoryType.QuickLaunch)[0];
            Assert.False(editor.Rename(legacyApp, "No change"));
            Assert.False(editor.Rename(pin, pin.Name));
            Assert.False(editor.Rename(pin, null));
            Assert.False(editor.Rename(null, "No change"));
            Assert.False(editor.Unpin(legacyApp));
            Assert.False(editor.ReorderPin(legacyApp, 0));
            Assert.False(editor.ReorderPin(pin, -1));
            Assert.False(editor.ReorderPin(pin, 99));
            Assert.False(editor.PinRange(null));
            Assert.False(editor.PinRange(new[] { legacyApp }, -2));
            Assert.False(editor.PinRange(new[] { legacyApp }, 99));
            Assert.Equal(0, saves);
            Assert.Equal(Imported, File.ReadAllText(path));
        });

        [Fact]
        public void SelectedPinIdentityAndElevationFlagsSurviveReorderAndReload() => Run((path, list) =>
        {
            var edit = new CatalogEditor(list);
            var pins = list.GetSpecialCategory(AppCategoryType.QuickLaunch);
            var selected = pins[1];
            selected.Target = "Z:\\different.exe --action";
            selected.AlwaysAdmin = false;
            Assert.True(edit.ReorderPin(selected, 0));
            Assert.Same(selected, pins[0]);
            Assert.True(edit.Unpin(selected));
            Assert.Equal("Z:\\Editor.exe --synthetic", pins[0].Target);
            Assert.True(pins[0].AlwaysAdmin);
            list.Serialize(path);
            var again = CategoryList.Deserialize(path);
            Assert.Equal(pins.Select(p => p.Target), again.GetSpecialCategory(AppCategoryType.QuickLaunch).Select(p => p.Target));
            int events = 0;
            list.CategoryChanged += (_, __) => events++;
            Assert.True(edit.Pin(new ApplicationInfo { Name = "One event", Path = "Z:\\event.exe" }));
            Assert.Equal(1, events);
        });
    }
}
