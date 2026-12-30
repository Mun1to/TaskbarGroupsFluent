#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace TaskbarGroups.Core
{
    /// <summary>
    /// Looks at an .svg before it is drawn. The file is somebody else's, and two things in
    /// one can do harm.
    ///
    /// It can point at a picture, a font or a sheet of styles on a web site or elsewhere on
    /// the disk. The library that draws it fetched some of them even when told not to, so
    /// they are taken out here: choosing an icon must not connect to anything.
    ///
    /// And a drawing can use parts of itself by name, and
    /// one whose parts name each other in a circle, or multiply at every step, never ends:
    /// drawing it takes the whole program down, with nothing to catch. So it is turned down
    /// here. All of this was seen happening.
    /// </summary>
    internal sealed class SvgCheck
    {
        // A drawing with this many shapes, or this far inside one another, is no icon.
        private const int MostShapes = 200_000, Deepest = 300;

        private static readonly Regex Uses = new(@"url\(\s*['""]?\s*#([^'"")\s]+)", RegexOptions.Compiled);
        private static readonly Regex Address = new(@"url\((?!\s*['""]?\s*(#|data:image/(png|jpe?g|gif|bmp|webp)[;,]))[^)]*\)?",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex Picture = new(@"^\s*data:image/(png|jpe?g|gif|bmp|webp)[;,]", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex Sheet = new(@"@(import|charset|namespace)[^;]*(;|$)|@font-face\s*(\{[^}]*\}?)?",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex Rule = new(@"([^{}]+)\{([^{}]*)\}", RegexOptions.Compiled);
        private static readonly Regex Selector = new(@"[.#]?[\w-]+|\*", RegexOptions.Compiled);

        // These name another element to act on it or to go to it, not to draw it.
        private static readonly HashSet<string> NotDrawn = new()
        { "a", "animate", "animateMotion", "animateTransform", "animateColor", "set", "discard" };

        private readonly Dictionary<string, XElement> _byId = new();
        private readonly Dictionary<string, List<string>> _byStyle = new();
        private readonly Dictionary<XElement, long> _weight = new();
        private readonly HashSet<XElement> _open = new();

        private SvgCheck(XElement root)
        {
            foreach (var element in root.DescendantsAndSelf())
            {
                if (element.Attribute("id")?.Value is { } id) _byId.TryAdd(id, element);
                if (element.Name.LocalName == "style") ReadStyle(element.Value);
            }
        }

        /// <summary>Whether drawing it comes to an end, and soon.</summary>
        public static bool Ends(XElement root) => new SvgCheck(root).Weigh(root, 0) <= MostShapes;

        /// <summary>
        /// Takes out of a drawing whatever points outside it. What stays is what names a part
        /// of the same file, or a picture written inside it; another drawing written inside
        /// goes too, since nobody would have looked at that one.
        /// </summary>
        public static void KeepInside(XElement root)
        {
            foreach (var element in root.DescendantsAndSelf().ToList())
            {
                foreach (var attribute in element.Attributes().Where(a => !a.IsNamespaceDeclaration).ToList())
                {
                    string name = attribute.Name.LocalName;
                    if (name is "href" or "src")
                    {
                        if (!attribute.Value.TrimStart().StartsWith('#') && !Picture.IsMatch(attribute.Value)) attribute.Remove();
                    }
                    else if (name == "base") attribute.Remove();
                    else if (attribute.Value.Contains('\\') || attribute.Value.Contains("url", StringComparison.OrdinalIgnoreCase))
                        attribute.Value = Plain(attribute.Value);
                }
                if (element.Name.LocalName == "style") element.Value = Sheet.Replace(Plain(element.Value), "");
                // Left with no picture to show, one of these would stop the rest from being drawn.
                else if (element.Name.LocalName == "feImage"
                    || element.Name.LocalName == "image" && !element.Attributes().Any(a => a.Name.LocalName == "href" && Picture.IsMatch(a.Value)))
                    element.Remove();
            }
        }

        // Styles can spell any letter as a number after a slash, an address too.
        private static string Plain(string css) => Address.Replace(css.Replace("\\", ""), "none");

        /// <summary>
        /// Gives a drawing with no size of its own the one of the area it shows. Without
        /// it, an area that does not start at zero came out with a margin.
        /// </summary>
        public static void GiveSize(XElement root)
        {
            float[] area = (root.Attribute("viewBox")?.Value ?? "")
                .Split(new[] { ' ', ',', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(n => float.TryParse(n, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : float.NaN).ToArray();
            if (area.Length != 4 || !(area[2] > 0) || !(area[3] > 0)) return;

            if (HasSize("width") && HasSize("height")) return;
            root.SetAttributeValue("width", area[2].ToString(CultureInfo.InvariantCulture));
            root.SetAttributeValue("height", area[3].ToString(CultureInfo.InvariantCulture));

            bool HasSize(string name) => root.Attribute(name)?.Value.Trim() is { Length: > 0 } v && v != "auto" && !v.EndsWith('%');
        }

        // How many shapes it comes to with everything it uses, or more than allowed.
        private long Weigh(XElement element, int depth)
        {
            if (_weight.TryGetValue(element, out long known)) return known;
            if (depth > Deepest || !_open.Add(element)) return MostShapes + 1L;

            long weight = 1;
            foreach (var inside in element.Elements().Concat(UsedBy(element)))
            {
                weight += Weigh(inside, depth + 1);
                if (weight > MostShapes) break;
            }
            _open.Remove(element);
            return _weight[element] = weight;
        }

        private IEnumerable<XElement> UsedBy(XElement element)
        {
            string name = element.Name.LocalName;
            if (name == "style" || NotDrawn.Contains(name)) yield break;

            var ids = new HashSet<string>();
            foreach (var attribute in element.Attributes())
            {
                if (attribute.Name.LocalName == "href" && attribute.Value.Trim() is ['#', .. var id]) ids.Add(id);
                foreach (Match use in Uses.Matches(attribute.Value)) ids.Add(use.Groups[1].Value);
            }
            if (_byStyle.Count > 0)
            {
                AddStyled("*");
                AddStyled(name);
                if (element.Attribute("id")?.Value is { } own) AddStyled("#" + own);
                foreach (string part in (element.Attribute("class")?.Value ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
                    AddStyled("." + part);
            }
            foreach (string used in ids)
                if (_byId.TryGetValue(used, out var target)) yield return target;

            void AddStyled(string key) { if (_byStyle.TryGetValue(key, out var used)) ids.UnionWith(used); }
        }

        // What the styles at the top make each class, id or kind of element use. An element
        // counts if any part of the rule names it, which can only be too careful.
        private void ReadStyle(string css)
        {
            foreach (Match rule in Rule.Matches(css))
            {
                var used = Uses.Matches(rule.Groups[2].Value).Select(m => m.Groups[1].Value).ToList();
                if (used.Count == 0) continue;
                foreach (Match part in Selector.Matches(rule.Groups[1].Value))
                {
                    if (!_byStyle.TryGetValue(part.Value, out var list)) _byStyle[part.Value] = list = new();
                    list.AddRange(used);
                }
            }
        }
    }
}
