// SPDX-License-Identifier: GPL-3.0-or-later
// SPDX-FileCopyrightText: 2026-2027 Denis Roio, Plan B foundation

using System;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Xml;
using System.Xml.Linq;
using PlanBDesktop.Common;

namespace PlanBDesktop.Infrastructure.ObjectModel
{
    /// <summary>Plays discrete SVG vector frames from bundled, offline-converted assets.</summary>
    public sealed class AnimatedSvgIcon : FrameworkElement
    {
        private const FrameworkPropertyMetadataOptions Redraw = FrameworkPropertyMetadataOptions.AffectsRender;
        private static readonly DependencyProperty FrameProperty = DependencyProperty.Register(
            "Frame", typeof(Drawing), typeof(AnimatedSvgIcon), new FrameworkPropertyMetadata(null, Redraw));
        public static readonly DependencyProperty AssetProperty = DependencyProperty.Register(
            nameof(Asset), typeof(string), typeof(AnimatedSvgIcon), new PropertyMetadata(null, Rebuild));
        public static readonly DependencyProperty FallbackProperty = DependencyProperty.Register(
            nameof(Fallback), typeof(ImageSource), typeof(AnimatedSvgIcon), new FrameworkPropertyMetadata(null, Redraw));
        public static readonly DependencyProperty TintProperty = DependencyProperty.Register(
            nameof(Tint), typeof(SolidColorBrush), typeof(AnimatedSvgIcon), new PropertyMetadata(Brushes.White, Rebuild));

        private ObjectAnimationUsingKeyFrames playback;
        private Settings settings;

        public string Asset { get => (string)GetValue(AssetProperty); set => SetValue(AssetProperty, value); }
        public ImageSource Fallback { get => (ImageSource)GetValue(FallbackProperty); set => SetValue(FallbackProperty, value); }
        public SolidColorBrush Tint { get => (SolidColorBrush)GetValue(TintProperty); set => SetValue(TintProperty, value); }
        public bool AnimateOnHover { get; set; } = true;

        public AnimatedSvgIcon()
        {
            Loaded += (_, _) =>
            {
                settings = Settings.Instance;
                settings.PropertyChanged += SettingsChanged;
                UpdateDrawing();
            };
            Unloaded += (_, _) =>
            {
                if (settings != null) settings.PropertyChanged -= SettingsChanged;
                settings = null;
                UpdateDrawing();
            };
            IsVisibleChanged += (_, _) => { if (!IsVisible) Stop(); };
        }

        public void Play()
        {
            if (settings?.AnimateMenuIcons != true || !IsVisible || !SystemParameters.ClientAreaAnimation || playback == null) return;
            BeginAnimation(FrameProperty, playback, HandoffBehavior.SnapshotAndReplace);
        }

        protected override void OnMouseEnter(MouseEventArgs e)
        {
            base.OnMouseEnter(e);
            if (AnimateOnHover) Play();
        }

        protected override void OnMouseLeave(MouseEventArgs e)
        {
            base.OnMouseLeave(e);
            Stop();
        }

        protected override void OnRender(DrawingContext context)
        {
            context.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
            if (GetValue(FrameProperty) is Drawing frame)
            {
                double size = Math.Min(ActualWidth, ActualHeight);
                context.PushTransform(new TranslateTransform((ActualWidth - size) / 2, (ActualHeight - size) / 2));
                context.PushTransform(new ScaleTransform(size / 32, size / 32));
                context.DrawDrawing(frame);
                context.Pop();
                context.Pop();
            }
            else if (Fallback is ImageSource image && image.Width > 0 && image.Height > 0)
            {
                double scale = Math.Min(ActualWidth / image.Width, ActualHeight / image.Height);
                var size = new Size(image.Width * scale, image.Height * scale);
                context.DrawImage(image, new Rect(new Point((ActualWidth - size.Width) / 2, (ActualHeight - size.Height) / 2), size));
            }
        }

        private void SettingsChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(Settings.AnimateMenuIcons)) UpdateDrawing();
        }

        private static void Rebuild(DependencyObject target, DependencyPropertyChangedEventArgs e) =>
            ((AnimatedSvgIcon)target).UpdateDrawing();

        private void Stop() => BeginAnimation(FrameProperty, null);

        private void UpdateDrawing()
        {
            Stop();
            playback = null;
            SetValue(FrameProperty, null);
            if (settings?.AnimateMenuIcons != true || string.IsNullOrEmpty(Asset)) return;

            using var stream = typeof(AnimatedSvgIcon).Assembly.GetManifestResourceStream("AnimatedIcons/" + Asset + ".svg");
            if (stream == null) return;
            using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            var svg = XElement.Load(reader);
            var ns = svg.Name.Namespace;
            var brush = new SolidColorBrush(Tint?.Color ?? Colors.White);
            brush.Freeze();
            var paths = svg.Element(ns + "defs").Elements(ns + "path")
                .ToDictionary(path => (string)path.Attribute("id"), path => ReadPath(path, brush));
            var timeline = new ObjectAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
            TimeSpan end = default;
            foreach (var group in svg.Elements(ns + "g"))
            {
                var frame = new DrawingGroup();
                foreach (var use in group.Elements(ns + "use"))
                    frame.Children.Add(paths[((string)use.Attribute("href")).Substring(1)]);
                frame.Freeze();

                if ((string)group.Attribute("opacity") == "1")
                {
                    SetValue(FrameProperty, frame);
                    continue;
                }

                var timing = group.Element(ns + "set");
                var start = Seconds(timing, "begin");
                end = start + Seconds(timing, "dur");
                timeline.KeyFrames.Add(new DiscreteObjectKeyFrame(frame, KeyTime.FromTimeSpan(start)));
            }
            timeline.Duration = new Duration(end);
            timeline.Freeze();
            playback = timeline;
        }

        private static TimeSpan Seconds(XElement element, string name) =>
            TimeSpan.FromSeconds(Number(((string)element.Attribute(name)).TrimEnd('s')));

        private static Drawing ReadPath(XElement element, SolidColorBrush brush)
        {
            var geometry = Geometry.Parse((string)element.Attribute("d")).Clone();
            var matrix = Matrix.Identity;
            foreach (Match match in Regex.Matches((string)element.Attribute("transform") ?? "", @"matrix\(([^)]*)\)"))
            {
                var values = match.Groups[1].Value.Split(',').Select(Number).ToArray();
                matrix.Prepend(new Matrix(values[0], values[1], values[2], values[3], values[4], values[5]));
            }
            geometry.Transform = new MatrixTransform(matrix);
            var pen = (string)element.Attribute("stroke") == "none" ? null :
                new Pen(brush, Number((string)element.Attribute("stroke-width")))
                {
                    StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round
                };
            var drawing = new DrawingGroup { Opacity = Number((string)element.Attribute("opacity")) };
            drawing.Children.Add(new GeometryDrawing((string)element.Attribute("fill") == "none" ? null : brush, pen, geometry));
            drawing.Freeze();
            return drawing;
        }

        private static double Number(string value) => double.Parse(value, CultureInfo.InvariantCulture);
    }
}
