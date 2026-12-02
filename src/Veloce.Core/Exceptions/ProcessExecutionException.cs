using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Veloce.Core.Services;

namespace Veloce.Core.Exceptions;

public class ProcessExecutionException : InvalidOperationException
{
    public string Executable { get; }
    public int ExitCode { get; }
    public string Arguments { get; }
    public string WorkingDirectory { get; }
    public IReadOnlyList<string> RecentOutput { get; }
    public string? LogFilePath { get; }

    public ProcessExecutionException(
        string executable,
        int exitCode,
        string arguments,
        string workingDirectory,
        IReadOnlyList<string> recentOutput,
        string? logFilePath = null)
        : base(BuildMessage(executable, exitCode, arguments, workingDirectory, recentOutput, logFilePath))
    {
        Executable = executable;
        ExitCode = exitCode;
        Arguments = arguments;
        WorkingDirectory = workingDirectory;
        RecentOutput = recentOutput;
        LogFilePath = logFilePath;
    }

    private static string BuildMessage(
        string executable,
        int exitCode,
        string arguments,
        string workingDirectory,
        IReadOnlyList<string> recentOutput,
        string? logFilePath)
    {
        bool pt = LocalizationService.Instance.IsPortuguese;
        var exeName = Path.GetFileName(executable);
        var sb = new StringBuilder();
        sb.AppendLine(pt
            ? $"O processo '{exeName}' falhou com código de saída {exitCode}."
            : $"Process '{exeName}' failed with exit code {exitCode}.");
        
        var nonBlank = recentOutput.Where(l => !string.IsNullOrWhiteSpace(l)).ToList();
        var errorLines = nonBlank.TakeLast(10).ToList();
        if (errorLines.Count > 0)
        {
            sb.AppendLine(pt ? "Últimas mensagens do processo:" : "Recent process output:");
            foreach (var line in errorLines)
            {
                sb.AppendLine($"  {line.Trim()}");
            }
        }

        if (!string.IsNullOrEmpty(logFilePath))
        {
            sb.AppendLine(pt ? $"Log completo em: {logFilePath}" : $"Full log at: {logFilePath}");
        }

        return sb.ToString().TrimEnd();
    }
}
