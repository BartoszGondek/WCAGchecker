using AccessAudit.AuditAndCompliance.Domain.Exceptions;

namespace AccessAudit.AuditAndCompliance.Domain.ValueObjects;

/// <summary>
/// Accessibility facts extracted from an HTML snapshot. The scan is linear and dependency-free (FF-01);
/// it recognises a small, automatically testable subset of WCAG and is not a full conformance audit.
/// </summary>
public sealed record ParsedDom
{
    private static readonly HashSet<string> SelfNamedInputs = ["hidden", "submit", "button", "reset", "image"];

    public bool HasPageLanguage { get; }
    public bool HasPageTitle { get; }
    public int ImagesWithoutAlternative { get; }
    public int UnlabelledFormControls { get; }
    public int ContactInputsWithoutAutocomplete { get; }
    public int PasswordInputsBlockingManagers { get; }

    public ParsedDom(string? html)
    {
        if (string.IsNullOrWhiteSpace(html)) throw new EmptyDomException();

        var labelTargets = new HashSet<string>();
        var controls = new List<(string? Id, bool IsNamed)>();
        var openLabels = 0;

        foreach (var tag in ReadTags(html))
        {
            var type = tag.Name == "input" ? (tag.Value("type") ?? "text").ToLowerInvariant() : null;
            switch (tag.Name)
            {
                case "html": HasPageLanguage |= !string.IsNullOrWhiteSpace(tag.Value("lang")); break;
                case "title": HasPageTitle |= !string.IsNullOrWhiteSpace(TextAfter(html, tag.End)); break;
                case "img" when !tag.Attributes.ContainsKey("alt"):
                case "input" when type == "image" && string.IsNullOrWhiteSpace(tag.Value("alt")):
                    ImagesWithoutAlternative++;
                    break;
                case "label":
                    openLabels++;
                    if (tag.Value("for") is { Length: > 0 } target) labelTargets.Add(target);
                    break;
                case "/label": openLabels = Math.Max(0, openLabels - 1); break;
            }

            if (tag.Name is "select" or "textarea" || (type is not null && !SelfNamedInputs.Contains(type)))
                controls.Add((tag.Value("id"), openLabels > 0 || HasOwnName(tag)));
            if (type is "email" or "tel" && string.IsNullOrWhiteSpace(tag.Value("autocomplete")))
                ContactInputsWithoutAutocomplete++;
            if (type == "password" && string.Equals(tag.Value("autocomplete"), "off", StringComparison.OrdinalIgnoreCase))
                PasswordInputsBlockingManagers++;
        }

        // A <label for> may appear after its control, so controls are judged only once all labels are known.
        UnlabelledFormControls = controls.Count(c => !c.IsNamed && (c.Id is null || !labelTargets.Contains(c.Id)));
    }

    private static bool HasOwnName(Tag tag) => !string.IsNullOrWhiteSpace(tag.Value("aria-label"))
        || !string.IsNullOrWhiteSpace(tag.Value("aria-labelledby")) || !string.IsNullOrWhiteSpace(tag.Value("title"));

    private static string TextAfter(string html, int start)
    {
        var end = html.IndexOf('<', start);
        return html[start..(end < 0 ? html.Length : end)];
    }

    private sealed record Tag(string Name, Dictionary<string, string> Attributes, int End)
    {
        public string? Value(string attribute) => Attributes.GetValueOrDefault(attribute);
    }

    /// <summary>Yields start tags ("img") and end tags ("/label"), skipping comments and script/style content.</summary>
    private static IEnumerable<Tag> ReadTags(string html)
    {
        var i = 0;
        while ((i = html.IndexOf('<', i)) >= 0)
        {
            if (string.CompareOrdinal(html, i, "<!--", 0, 4) == 0)
            {
                i = html.IndexOf("-->", i + 4, StringComparison.Ordinal);
                if (i < 0) yield break;
                continue;
            }

            var nameStart = ++i;
            if (i < html.Length && html[i] == '/') i++;
            if (i >= html.Length || !char.IsAsciiLetter(html[i])) continue;
            while (i < html.Length && !char.IsWhiteSpace(html[i]) && html[i] is not ('>' or '/')) i++;
            var name = html[nameStart..i].ToLowerInvariant();

            var attributes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            while (i < html.Length && html[i] != '>') ReadAttribute(html, ref i, attributes);
            if (i >= html.Length) yield break; // Unterminated tag: ignored, as browsers do.
            yield return new Tag(name, attributes, ++i);

            if (name is "script" or "style")
            {
                i = html.IndexOf("</" + name, i, StringComparison.OrdinalIgnoreCase);
                if (i < 0) yield break;
            }
        }
    }

    private static void ReadAttribute(string html, ref int i, Dictionary<string, string> attributes)
    {
        if (char.IsWhiteSpace(html[i]) || html[i] is '/' or '=') { i++; return; }

        var start = i;
        while (i < html.Length && !char.IsWhiteSpace(html[i]) && html[i] is not ('=' or '>' or '/')) i++;
        var name = html[start..i];
        var next = i;
        while (next < html.Length && char.IsWhiteSpace(html[next])) next++;

        var value = "";
        if (next < html.Length && html[next] == '=')
        {
            i = next + 1;
            while (i < html.Length && char.IsWhiteSpace(html[i])) i++;
            if (i < html.Length && html[i] is ('"' or '\''))
            {
                var quote = html[i++];
                var end = html.IndexOf(quote, i);
                if (end < 0) end = html.Length;
                value = html[i..end];
                i = Math.Min(end + 1, html.Length);
            }
            else
            {
                start = i;
                while (i < html.Length && !char.IsWhiteSpace(html[i]) && html[i] != '>') i++;
                value = html[start..i];
            }
        }
        attributes.TryAdd(name, value); // The first occurrence wins, as in browsers.
    }
}
