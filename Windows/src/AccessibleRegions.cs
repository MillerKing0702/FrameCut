using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Automation;

namespace FrameCutDesktop
{
    // Only the background reader touches provider objects. Bulk-cache geometry for one level at a time.
    internal sealed class AccessibleRegions
    {
        private readonly Dictionary<AutomationElement, AutomationElementCollection> levels =
            new Dictionary<AutomationElement, AutomationElementCollection>();
        private readonly CacheRequest request = new CacheRequest();
        private readonly AutomationElement root;

        internal AccessibleRegions(IntPtr hwnd)
        {
            root = AutomationElement.FromHandle(hwnd);
            request.Add(AutomationElement.BoundingRectangleProperty);
            request.Add(AutomationElement.ControlTypeProperty);
            request.Add(AutomationElement.IsOffscreenProperty);
            request.TreeFilter = Automation.ControlViewCondition;
        }

        private AutomationElementCollection Children(AutomationElement node)
        {
            AutomationElementCollection children;
            if (levels.TryGetValue(node, out children)) return children;
            using (request.Activate()) children = node.FindAll(TreeScope.Children, Automation.ControlViewCondition);
            if (levels.Count >= 96) levels.Clear();
            levels[node] = children;
            return children;
        }

        internal bool Deferred { get; private set; }

        internal List<Rectangle> Under(Point cursor, Rectangle window)
        {
            Deferred = false;
            var found = new List<Rectangle>();
            var clock = Stopwatch.StartNew();
            int branches = 0;
            Walk(root, cursor, window, 0, ref branches, found, clock);
            return found;
        }

        private void Walk(AutomationElement parent, Point cursor, Rectangle limit, int depth,
            ref int branches, List<Rectangle> found, Stopwatch clock)
        {
            if (depth >= 32 || branches++ >= 72) return;
            if (clock.ElapsedMilliseconds >= 180) { Deferred = true; return; }
            var children = Children(parent);
            foreach (AutomationElement child in children) {
                var info = child.Cached;
                var r = info.BoundingRectangle;
                if (info.IsOffscreen) continue;
                if (r.IsEmpty || r.Width < 1 || r.Height < 1) {
                    // Some providers expose a geometry-free Group above the first real pane.
                    if (depth < 4 && (info.ControlType == ControlType.Group || info.ControlType == ControlType.Pane))
                        Walk(child,cursor,limit,depth+1,ref branches,found,clock);
                    continue;
                }
                var bounds = Rectangle.Intersect(limit, Rectangle.FromLTRB((int)Math.Floor(r.Left), (int)Math.Floor(r.Top),
                    (int)Math.Ceiling(r.Right), (int)Math.Ceiling(r.Bottom)));
                if (!bounds.Contains(cursor)) continue;
                var type = info.ControlType;
                // Ignore inline labels and glyphs; the surrounding actionable control is the useful target.
                if (bounds.Width >= 12 && bounds.Height >= 10 &&
                    (type != ControlType.Text || bounds.Height >= 44 && bounds.Width >= 85))
                    found.Add(bounds);
                if (type != ControlType.Text && type != ControlType.Image && type != ControlType.Button &&
                    type != ControlType.CheckBox && type != ControlType.Hyperlink && type != ControlType.Edit)
                    Walk(child,cursor,bounds,depth+1,ref branches,found,clock);
            }
        }
    }
}
