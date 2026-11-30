using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using System;
using System.Collections.Generic;
using System.Numerics;
using Windows.Foundation;


namespace FluentSensors.Common.UI
{
    // the slide of reordered items:
    // after the items of an ItemsControl changed places (the taskbar graphs after a sort), each one glides from its
    // old place into the new one instead of jumping there
    //
    // two calls around the change:
    // - Capture, before it; where every realized item stands, relative to the list
    // - Play, after it; lays the list out, then starts every item that moved at its old place and glides it to the new one
    // how:
    // - the layout is final at once; only the composition Translation of the container runs, from old minus new to zero
    // - the places are keyed by the item, not the container, so an item whose container the list rebuilt slides too
    public static class ItemsMoveAnimation
    {
        // Fluent 2 decelerate, the curve of the taskbar widget startup
        private static readonly Vector2 EaseControl1 = new(0.0f, 0.0f);
        private static readonly Vector2 EaseControl2 = new(0.0f, 1.0f);

        // where every realized item stands now, relative to the list
        public static Dictionary<object, Point> Capture(ItemsControl items)
        {
            var places = new Dictionary<object, Point>();
            foreach (var item in items.Items)
            {
                if (item != null && items.ContainerFromItem(item) is UIElement container)
                {
                    places[item] = container.TransformToVisual(items).TransformPoint(new Point(0, 0));
                }
            }
            return places;
        }

        // lays the list out and slides every item that moved from its captured place; durationMs per slide
        public static void Play(ItemsControl items, Dictionary<object, Point> places, int durationMs)
        {
            items.UpdateLayout();

            foreach (var item in items.Items)
            {
                if (item == null || !places.TryGetValue(item, out var old)) continue;
                if (items.ContainerFromItem(item) is not UIElement container) continue;

                var now = container.TransformToVisual(items).TransformPoint(new Point(0, 0));
                var delta = new Vector3((float)(old.X - now.X), (float)(old.Y - now.Y), 0);
                if (delta == Vector3.Zero) continue;

                ElementCompositionPreview.SetIsTranslationEnabled(container, true);
                var visual = ElementCompositionPreview.GetElementVisual(container);
                var compositor = visual.Compositor;

                var slide = compositor.CreateVector3KeyFrameAnimation();
                slide.InsertKeyFrame(0.0f, delta);
                slide.InsertKeyFrame(1.0f, Vector3.Zero, compositor.CreateCubicBezierEasingFunction(EaseControl1, EaseControl2));
                slide.Duration = TimeSpan.FromMilliseconds(durationMs);
                visual.StartAnimation("Translation", slide);
            }
        }
    }
}
