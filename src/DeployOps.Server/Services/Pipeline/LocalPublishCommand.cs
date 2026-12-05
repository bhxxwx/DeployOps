using System.Text.RegularExpressions;
using DeployOps.Server.Security;

namespace DeployOps.Server.Services.Pipeline;

internal static partial class LocalPublishCommand
{
    internal const string OutputVariable = "DEPLOYOPS_LOCAL_PUBLISH_DIR";

    internal static void ValidateDirectory(string directory)
    {
        if (directory.IndexOfAny(['"', '\r', '\n', '\0']) >= 0)
            throw new DeployOpsException("INVALID_PROJECT", "本地发布目录包含无效字符。");
    }

    // Skip quoted arguments and stop at shell operators so only dotnet publish's output is bound.
    [GeneratedRegex("""^(\s*dotnet\s+publish\b(?:[^"\r\n&|<>]|"[^"\r\n]*")*?\s+(?:-o|--output)\s+)("[^"]*"|[^\s"&|<>]+)(?=\s|$)""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex OutputOption();

    internal static string? WithOutput(string? command, string directory, string? replacementArgument = null)
    {
        if (command is null) return null;
        var match = OutputOption().Match(command);
        if (!match.Success) return command;

        var argument = match.Groups[2];
        var quotedDirectory = "\"" + EscapeTrailingBackslashes(directory) + "\"";
        if (argument.Value is not ("./publish" or "\"./publish\"") &&
            argument.Value != directory && argument.Value != quotedDirectory)
            return command;

        return command.Remove(argument.Index, argument.Length).Insert(argument.Index, replacementArgument ?? quotedDirectory);
    }

    internal static string EscapeTrailingBackslashes(string path)
        => path + path[path.TrimEnd('\\').Length..];
}
