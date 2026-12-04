using MauiPerfDebugOverlay.Models.Internal;
using System.Reflection;

namespace MauiPerfDebugOverlay.Services
{
    internal class DumpCurrentPageService
    {
        static readonly HashSet<string> IgnoredProperties = new()
        {
            "Content",
            "Navigation",
            "Window",
            "Width",
            "Height",
            "IsFocused",
            "ContentSize"
        };

        /// <summary>
        /// Dumps the page that contains <paramref name="origin"/> (normally the overlay itself).
        /// Falls back to the active page of the first window.
        /// </summary>
        public TreeNode DumpCurrentPage(Element? origin = null)
        {
            var currentPage = FindOwningPage(origin) ?? GetCurrentActivePage();
            if (currentPage == null)
                return new TreeNode { Name = "NoActivePage" };

            return DumpElement(currentPage);
        }

        private static Page? FindOwningPage(Element? element)
        {
            for (var e = element; e != null; e = e.Parent)
                if (e is Page page)
                    return page;
            return null;
        }

        // Based on https://github.com/davidortinau/Plugin.Maui.DebugOverlay (original author David Ortinau),
        // using Window.Page instead of the obsolete Application.MainPage.
        private static Page? GetCurrentActivePage()
        {
            var rootPage = Microsoft.Maui.Controls.Application.Current?.Windows.FirstOrDefault()?.Page;

            return rootPage switch
            {
                null => null,
                Shell shell => shell.CurrentPage,
                NavigationPage navigationPage => navigationPage.CurrentPage,
                TabbedPage tabbedPage => tabbedPage.CurrentPage,
                FlyoutPage flyoutPage => flyoutPage.Detail,
                _ => rootPage
            };
        }

        private TreeNode DumpElement(Element element)
        {
            var node = new TreeNode
            {
                Id = element.Id,
                Name = element.GetType().Name,
                LoadTimeMs = LoadTimeMetricsStore.Instance.GetValue(element),
                Properties = element is BindableObject bo
                    ? DumpExplicitProperties(bo)
                    : null,
                Children = new List<TreeNode>()
            };

            if (element.GetType() == typeof(Controls.PerformanceOverlayView))
                return node;

            if (element is Layout layout)
            {
                foreach (var child in layout.Children)
                    if (child is Element newElement)
                        node.Children.Add(DumpElement(newElement));
            }
            else if (element is ContentView contentView && contentView.Content is Element cvElement)
            {
                node.Children.Add(DumpElement(cvElement));
            }
            else if (element is ContentPage contentPage && contentPage.Content is Element cpElement)
            {
                node.Children.Add(DumpElement(cpElement));
            }
            else if (element is Shell shell)
            {
                foreach (var item in shell.Items)
                    if (item is Element newElement)
                        node.Children.Add(DumpElement(newElement));
            }
            else if (element is ScrollView scrollView && scrollView.Content is Element svElement)
            {
                node.Children.Add(DumpElement(svElement));
            }
            else if (element is Border border && border.Content is Element bElement)
            {
                node.Children.Add(DumpElement(bElement));
            }

            return node;
        }

        private Dictionary<string, object> DumpExplicitProperties(BindableObject obj)
        {
            var props = new Dictionary<string, object>();
            var type = obj.GetType();
            var fields = type.GetFields(
                BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy);

            // 1️⃣ aflăm proprietățile din Style (dacă există)
            var ignoredFromStyle = new HashSet<string>();
            if (obj is VisualElement ve && ve.Style != null)
            {
                foreach (var setter in ve.Style.Setters)
                {
                    if (setter is Setter s && s.Property != null)
                    {
                        var styledValue = s.Value;
                        var currentValue = obj.GetValue(s.Property);
                        if (Equals(currentValue, styledValue))
                        {
                            ignoredFromStyle.Add(s.Property.PropertyName);
                        }
                    }
                }
            }

            // 2️⃣ parcurgem toate BindableProperty
            foreach (var field in fields)
            {
                if (field.FieldType == typeof(BindableProperty))
                {
                    var bp = (BindableProperty)field.GetValue(null);

                    // ignoră anumite proprietăți globale
                    if (IgnoredProperties.Contains(bp.PropertyName))
                        continue;

                    // ignoră proprietățile venite din style
                    if (ignoredFromStyle.Contains(bp.PropertyName))
                        continue;

                    var currentValue = obj.GetValue(bp);
                    var defaultValue = bp.DefaultValue;

                    if (!IsDefaultValue(currentValue, defaultValue))
                    {
                        props[bp.PropertyName] = FormatValue(currentValue);
                    }
                }
            }

            return props;
        }




        private bool IsDefaultValue(object currentValue, object defaultValue)
        {
            if (Equals(currentValue, defaultValue))
                return true;

            // string special case: null vs ""
            if (defaultValue == null && currentValue is string s && string.IsNullOrEmpty(s))
                return true;

            // collection special case: null vs empty
            if (defaultValue == null && currentValue is System.Collections.ICollection col && col.Count == 0)
                return true;

            return false;
        }

        private string FormatValue(object value)
        {
            switch (value)
            {
                case Thickness t:
                    return $"{t.Left},{t.Top},{t.Right},{t.Bottom}";
                case Color c:
                    return c.ToArgbHex();
                case Microsoft.Maui.Font f:
                    return f.ToString();
                case Style s:
                    var setters = string.Join(", ", s.Setters.Select(setter =>
                        setter is Setter ss ? $"{ss.Property.PropertyName}={ss.Value}" : ""));
                    return $"Style(Target={s.TargetType?.Name}, Setters=[{setters}])";
                default:
                    return value?.ToString() ?? "null";
            }
        }


    }
}
