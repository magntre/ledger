using System.Text.RegularExpressions;

namespace Magntre.Ledger.Server.Tests;

internal static partial class PageContract
{
    private static readonly string[] ImageExtensions = [".png", ".jpg", ".jpeg", ".gif", ".webp"];

    public static List<string> CheckFolder(string folder)
    {
        var problems = new List<string>();
        var files = new SortedSet<string>(StringComparer.Ordinal);
        Walk(new DirectoryInfo(folder), string.Empty, files, problems);

        if (!files.Any(IsPage))
        {
            problems.Add("the folder holds no page");
        }

        foreach (var file in files)
        {
            problems.AddRange(NameProblems(file));
        }

        foreach (var file in files.Where(IsPage))
        {
            problems.AddRange(CheckPage(File.ReadAllText(Path.Combine(folder, file)), file, files));
        }

        return problems;
    }

    public static List<string> CheckPage(string text, string page, ISet<string> files)
    {
        var problems = new List<string>();
        if (text.StartsWith("---", StringComparison.Ordinal))
        {
            problems.Add("must not start with front matter");
        }
        else if (!Title().IsMatch(text))
        {
            problems.Add("must start with a \"# Title\" line");
        }

        var masked = Mask(text);
        if (RawHtml().IsMatch(masked))
        {
            problems.Add("must not contain raw HTML");
        }

        foreach (var (target, image) in LinksIn(masked))
        {
            var problem = LinkProblem(target, page, files, image);
            if (problem is not null)
            {
                problems.Add(problem);
            }
        }

        foreach (Match address in EmailAddress().Matches(text))
        {
            var parts = address.Value.Split('@');
            if (parts[0] != "noreply" && !ExampleDomain().IsMatch(parts[1]))
            {
                problems.Add($"contains the email address {address.Value}");
            }
        }

        if (HomePath().IsMatch(text))
        {
            problems.Add("contains a home directory path");
        }

        return [.. problems.Select(problem => $"{page}: {problem}")];
    }

    private static bool IsPage(string file) => file.EndsWith(".md", StringComparison.Ordinal);

    private static void Walk(DirectoryInfo folder, string prefix, SortedSet<string> files, List<string> problems)
    {
        foreach (var entry in folder.EnumerateFileSystemInfos())
        {
            var relative = prefix + entry.Name;
            if (entry.LinkTarget is not null)
            {
                problems.Add($"{relative}: must not be a symbolic link");
            }
            else if (entry is DirectoryInfo directory)
            {
                Walk(directory, relative + "/", files, problems);
            }
            else if (IsPage(relative) || ImageExtensions.Contains(entry.Extension, StringComparer.OrdinalIgnoreCase))
            {
                files.Add(relative);
            }
        }
    }

    private static IEnumerable<string> NameProblems(string file)
    {
        var parts = file.Split('/');
        foreach (var folder in parts[..^1].Where(part => !Segment().IsMatch(part)))
        {
            yield return $"{file}: folder name {folder} must be lowercase letters, digits and hyphens";
        }

        var accepted = IsPage(file) ? PageFile().IsMatch(parts[^1]) : ImageFile().IsMatch(parts[^1]);
        if (!accepted)
        {
            yield return $"{file}: file name must be lowercase letters, digits and hyphens (README.md is allowed)";
        }
    }

    private static string Mask(string text) => InlineCode().Replace(FencedCode().Replace(text, Blank), Blank);

    private static string Blank(Match match) => NotNewline().Replace(match.Value, " ");

    private static IEnumerable<(string Target, bool? Image)> LinksIn(string masked)
    {
        foreach (Match match in InlineLink().Matches(masked))
        {
            yield return (match.Groups[2].Value, match.Groups[1].Value == "!");
        }

        foreach (Match match in ReferenceDefinition().Matches(masked))
        {
            yield return (match.Groups[1].Value, null);
        }
    }

    private static string? LinkProblem(string target, string page, ISet<string> files, bool? image)
    {
        if (target.StartsWith('#'))
        {
            return null;
        }

        if (Scheme().IsMatch(target))
        {
            return AllowedScheme().IsMatch(target) ? null : $"link {target} must be https or mailto";
        }

        if (target.StartsWith('/'))
        {
            return $"link {target} must be relative";
        }

        var resolved = Resolve(page, target.Split('#', '?')[0]);
        if (resolved is null || !files.Contains(resolved))
        {
            return $"link {target} does not lead to a page or image in the same folder";
        }

        var isImage = !IsPage(resolved);
        return image switch
        {
            true when !isImage => $"image {target} is not an image file",
            false when isImage => $"link {target} must lead to a page, not an image",
            _ => null,
        };
    }

    private static string? Resolve(string page, string location)
    {
        var segments = page.Split('/')[..^1].ToList();
        foreach (var part in location.Split('/'))
        {
            if (part is "" or ".")
            {
                continue;
            }

            if (part == "..")
            {
                if (segments.Count == 0)
                {
                    return null;
                }

                segments.RemoveAt(segments.Count - 1);
            }
            else
            {
                segments.Add(part);
            }
        }

        return string.Join('/', segments);
    }

    [GeneratedRegex(@"^# +\S")]
    private static partial Regex Title();

    [GeneratedRegex(@"<(?!https?://[^\s>]+>)[A-Za-z!/?]")]
    private static partial Regex RawHtml();

    [GeneratedRegex(@"^ {0,3}(`{3,}|~{3,})[^\n]*\n[\s\S]*?(?:\n {0,3}\1[`~]*[ \t]*\r?(?=\n|\z)|\z)", RegexOptions.Multiline)]
    private static partial Regex FencedCode();

    [GeneratedRegex(@"(`+)[^`\n]+?\1")]
    private static partial Regex InlineCode();

    [GeneratedRegex(@"[^\n]")]
    private static partial Regex NotNewline();

    [GeneratedRegex(@"(!?)\[[^\]\n]*\]\(\s*([^)\s]+)(?:\s+""[^""\n]*"")?\s*\)")]
    private static partial Regex InlineLink();

    [GeneratedRegex(@"^ {0,3}\[[^\]\n]+\]:[ \t]*(\S+)", RegexOptions.Multiline)]
    private static partial Regex ReferenceDefinition();

    [GeneratedRegex(@"^[a-z][a-z0-9+.-]*:", RegexOptions.IgnoreCase)]
    private static partial Regex Scheme();

    [GeneratedRegex(@"^(?:https|mailto):", RegexOptions.IgnoreCase)]
    private static partial Regex AllowedScheme();

    [GeneratedRegex(@"^[a-z0-9][a-z0-9-]*$")]
    private static partial Regex Segment();

    [GeneratedRegex(@"^(?:README|[a-z0-9][a-z0-9-]*)\.md$")]
    private static partial Regex PageFile();

    [GeneratedRegex(@"^[a-z0-9][a-z0-9-]*\.(?:png|jpe?g|gif|webp)$")]
    private static partial Regex ImageFile();

    [GeneratedRegex(@"[A-Za-z0-9._%+-]+@[A-Za-z0-9-]+(?:\.[A-Za-z0-9-]+)+")]
    private static partial Regex EmailAddress();

    [GeneratedRegex(@"(?:^|\.)(?:example\.(?:com|org|net)|example|invalid|test|localhost)$")]
    private static partial Regex ExampleDomain();

    [GeneratedRegex(@"/Users/|[A-Za-z]:\\Users\\")]
    private static partial Regex HomePath();
}
