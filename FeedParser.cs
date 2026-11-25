using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using HtmlAgilityPack;

namespace RSSer;

public sealed class FeedFormatException(string message, Exception? innerException = null)
    : Exception(message, innerException);

public sealed record ParsedFeed(string? Title, IReadOnlyList<FeedEntry> Entries);

public static class FeedParser
{
    public static ParsedFeed Parse(Stream stream)
    {
        XDocument document;
        try
        {
            using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            document = XDocument.Load(reader);
        }
        catch (XmlException ex)
        {
            throw new FeedFormatException("The address did not return valid XML. It is probably a web page rather than an RSS feed.", ex);
        }

        var root = document.Root;
        var container = root?.Name.LocalName switch
        {
            "rss" => root.Elements().FirstOrDefault(element => element.Name.LocalName == "channel"),
            "RDF" when root.Elements().Any(element => element.Name.LocalName == "channel") => root,
            "feed" when root.Name.NamespaceName == "http://www.w3.org/2005/Atom" => root,
            _ => null
        };
        if (container is null)
        {
            var rootName = root?.Name.LocalName ?? "(empty)";
            throw new FeedFormatException($"The address returned XML, but not an RSS or Atom feed (root element <{rootName}>).");
        }

        var title = ReadText(container.Elements().FirstOrDefault(element => element.Name.LocalName == "title"));
        var entries = container.Elements()
            .Where(element => element.Name.LocalName is "item" or "entry")
            .Select(ParseEntry)
            .OrderByDescending(entry => entry.PublishedAt ?? DateTimeOffset.MinValue)
            .ToList();
        return new ParsedFeed(title, entries);
    }

    private static FeedEntry ParseEntry(XElement element)
    {
        string? Value(string name) => element.Elements().FirstOrDefault(child => child.Name.LocalName == name)?.Value;
        var title = ReadText(element.Elements().FirstOrDefault(child => child.Name.LocalName == "title"));
        if (string.IsNullOrWhiteSpace(title))
        {
            title = "Untitled entry";
        }

        var linkElement = element.Elements().FirstOrDefault(child => child.Name.LocalName == "link");
        var link = (string?)linkElement?.Attribute("href") ?? linkElement?.Value;
        var id = Value("guid") ?? Value("id") ?? link ?? title + Value("pubDate") + Value("published") + Value("updated");
        var dateText = Value("pubDate") ?? Value("published") ?? Value("updated") ?? Value("date");
        DateTimeOffset? publishedAt = DateTimeOffset.TryParse(dateText, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsedDate)
            ? parsedDate
            : null;
        var summaryElement = element.Elements().FirstOrDefault(child => child.Name.LocalName == "description")
            ?? element.Elements().FirstOrDefault(child => child.Name.LocalName == "summary")
            ?? element.Elements().FirstOrDefault(child => child.Name.LocalName == "content");
        var summary = ReadText(summaryElement, rssHtml: true) ?? string.Empty;
        if (summary.Length > 300)
        {
            summary = summary[..297] + "…";
        }

        Uri.TryCreate(link?.Trim(), UriKind.Absolute, out var linkUri);
        return new FeedEntry(id, title, summary, publishedAt, linkUri);
    }

    private static string? ReadText(XElement? element, bool rssHtml = false)
    {
        if (element is null)
        {
            return null;
        }

        var isAtom = element.Name.NamespaceName == "http://www.w3.org/2005/Atom";
        var type = (string?)element.Attribute("type") ?? "text";
        var isHtml = isAtom ? type is "html" or "xhtml" or "text/html" or "application/xhtml+xml" : rssHtml;
        var text = element.Value;
        if (isHtml)
        {
            var document = new HtmlAgilityPack.HtmlDocument();
            document.LoadHtml(element.HasElements
                ? string.Concat(element.Nodes().Select(node => node.ToString()))
                : text);
            var builder = new StringBuilder();
            AppendHtmlText(document.DocumentNode, builder);
            text = builder.ToString();
        }

        return string.Join(" ", text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    private static void AppendHtmlText(HtmlNode node, StringBuilder builder)
    {
        if (node.NodeType == HtmlNodeType.Text)
        {
            builder.Append(WebUtility.HtmlDecode(((HtmlTextNode)node).Text));
            return;
        }
        if (node.NodeType == HtmlNodeType.Comment || node.Name is "script" or "style" or "head" or "template")
        {
            return;
        }

        var separatesText = node.Name is "p" or "div" or "br" or "hr" or "li" or "ul" or "ol"
            or "blockquote" or "section" or "article" or "h1" or "h2" or "h3" or "h4" or "h5" or "h6"
            or "table" or "tr" or "td" or "th" or "pre";
        if (separatesText)
        {
            builder.Append(' ');
        }
        foreach (var child in node.ChildNodes)
        {
            AppendHtmlText(child, builder);
        }
        if (separatesText)
        {
            builder.Append(' ');
        }
    }
}
