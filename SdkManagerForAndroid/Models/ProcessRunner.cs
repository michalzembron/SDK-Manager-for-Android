using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace SdkManagerForAndroid.Models;

public sealed record ProcessResult(int ExitCode, bool Cancelled, string? StartError = null);

/// <summary>A yes/no question the tool is blocked on, with the text printed since the previous question.</summary>
public sealed record ToolPrompt(string Question, string Context);

/// <summary>
/// Splits console output into lines while keeping the unterminated tail available.
/// sdkmanager prints its (y/N) prompts without a line ending, so line-based readers never see them.
/// </summary>
public sealed class ConsoleTextSplitter
{
    private readonly StringBuilder _pending = new();
    private bool _lastWasCarriageReturn;

    public string Pending => _pending.ToString();

    public void Feed(ReadOnlySpan<char> text, Action<string> onLine)
    {
        foreach (var c in text)
        {
            if (c == '\n' && _lastWasCarriageReturn)
            {
                _lastWasCarriageReturn = false;
                continue;
            }

            _lastWasCarriageReturn = c == '\r';
            if (c is '\r' or '\n')
            {
                onLine(_pending.ToString());
                _pending.Clear();
            }
            else
            {
                _pending.Append(c);
            }
        }
    }

    public string TakePending()
    {
        var text = _pending.ToString();
        _pending.Clear();
        return text;
    }

    public static bool IsPrompt(string text)
    {
        var trimmed = text.TrimEnd();
        return trimmed.EndsWith("(y/N)?", StringComparison.OrdinalIgnoreCase)
               || trimmed.EndsWith("(y/N):", StringComparison.OrdinalIgnoreCase)
               || trimmed.EndsWith("[y/N]:", StringComparison.OrdinalIgnoreCase)
               || trimmed.EndsWith("[y/N]", StringComparison.OrdinalIgnoreCase);
    }
}

public static class ProcessRunner
{
    private const int MaxPromptContextLines = 5000;

    public static async Task<ProcessResult> RunAsync(
        string executable,
        string arguments,
        string workingDirectory,
        IReadOnlyDictionary<string, string> environment,
        Action<string>? onStdout,
        Action<string>? onStderr,
        Func<ToolPrompt, CancellationToken, Task<bool>>? onPrompt,
        CancellationToken cancellationToken)
    {
        using var process = new Process();
        process.StartInfo.FileName = executable;
        process.StartInfo.Arguments = arguments;
        process.StartInfo.WorkingDirectory = workingDirectory;
        process.StartInfo.UseShellExecute = false;
        process.StartInfo.RedirectStandardOutput = true;
        process.StartInfo.RedirectStandardError = true;
        process.StartInfo.RedirectStandardInput = true;
        process.StartInfo.CreateNoWindow = true;

        foreach (var (name, value) in environment)
            process.StartInfo.EnvironmentVariables[name] = value;

        try
        {
            process.Start();
        }
        catch (Exception ex)
        {
            return new ProcessResult(-1, false, ex.Message);
        }

        await using var killOnCancel = cancellationToken.Register(() => KillTree(process));

        var promptContext = new Queue<string>();
        var stdoutPump = PumpAsync(process.StandardOutput, process, onStdout, promptContext, onPrompt, cancellationToken);
        var stderrPump = PumpAsync(process.StandardError, process, onStderr, null, null, cancellationToken);

        try
        {
            await Task.WhenAll(stdoutPump, stderrPump);
            await process.WaitForExitAsync(CancellationToken.None);
        }
        catch (OperationCanceledException)
        {
            KillTree(process);
            await process.WaitForExitAsync(CancellationToken.None);
        }

        return new ProcessResult(process.ExitCode, cancellationToken.IsCancellationRequested);
    }

    private static async Task PumpAsync(
        StreamReader reader,
        Process process,
        Action<string>? onLine,
        Queue<string>? promptContext,
        Func<ToolPrompt, CancellationToken, Task<bool>>? onPrompt,
        CancellationToken cancellationToken)
    {
        var splitter = new ConsoleTextSplitter();
        var buffer = new char[4096];

        void HandleLine(string line)
        {
            onLine?.Invoke(line);
            if (promptContext == null) return;

            promptContext.Enqueue(line);
            if (promptContext.Count > MaxPromptContextLines)
                promptContext.Dequeue();
        }

        int read;
        while ((read = await reader.ReadAsync(buffer.AsMemory(), CancellationToken.None)) > 0)
        {
            splitter.Feed(buffer.AsSpan(0, read), HandleLine);

            if (onPrompt == null || !ConsoleTextSplitter.IsPrompt(splitter.Pending))
                continue;

            var question = splitter.TakePending().Trim();
            onLine?.Invoke(question);

            var context = string.Join(Environment.NewLine, promptContext!);
            promptContext!.Clear();

            var answer = await onPrompt(new ToolPrompt(question, context), cancellationToken);
            try
            {
                await process.StandardInput.WriteLineAsync(answer ? "y" : "n");
                await process.StandardInput.FlushAsync(CancellationToken.None);
            }
            catch (IOException)
            {
                // The tool exited while waiting for the answer
            }
        }

        var tail = splitter.TakePending();
        if (!string.IsNullOrEmpty(tail))
            HandleLine(tail);
    }

    private static void KillTree(Process process)
    {
        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
            // Already gone
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // Exiting or inaccessible: nothing left to stop
        }
    }
}
