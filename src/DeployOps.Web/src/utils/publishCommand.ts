export const defaultPublishCommand = 'dotnet publish -c Release -r linux-x64 --self-contained false -o ./publish';

// Match the output argument of dotnet publish, skipping quoted arguments and shell command separators.
const outputOption = /^(\s*dotnet\s+publish\b(?:[^"\r\n&|<>]|"[^"\r\n]*")*?\s+(?:-o|--output)\s+)("[^"]*"|[^\s"&|<>]+)(?=\s|$)/i;

function outputArgument(directory: string) {
  const path = directory.trim();
  if (!path || /["\r\n\0]/.test(path)) return './publish';
  // A closing quote after a Windows path needs its trailing backslashes doubled.
  return '"' + path.replace(/\\+$/, (slashes) => slashes + slashes) + '"';
}

export function updatePublishOutput(command: string, previousDirectory: string, directory: string) {
  return command.replace(outputOption, (match, prefix: string, argument: string) => {
    if (argument === './publish' || argument === '"./publish"' ||
        argument === outputArgument(previousDirectory) || argument === previousDirectory.trim()) {
      return prefix + outputArgument(directory);
    }
    return match;
  });
}
