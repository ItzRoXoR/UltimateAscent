using System;
using System.Collections.Generic;
using BepInEx.Logging;
using UnityEngine;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// Everything the mod says went wrong during a test, and every exception that came through its code: a rule that fails is
/// switched off and the game goes on, so a test that does not look for just that rule would pass.
/// </summary>
internal sealed class ModErrors : ILogListener
{
    private static readonly List<string> seen = new List<string>();
    private static ModErrors listening;

    internal static IReadOnlyList<string> Seen => seen;

    /// <summary>Errors a check has made itself: they do not count. Returns how many there were.</summary>
    internal static int Forget(string with) => seen.RemoveAll(error => error.Contains(with));

    internal static void Listen()
    {
        if (listening != null)
        {
            return;
        }
        listening = new ModErrors();
        BepInEx.Logging.Logger.Listeners.Add(listening);
        Application.logMessageReceived += Heard;
    }

    private static void Heard(string text, string stack, LogType type)
    {
        if (type == LogType.Exception && stack != null && stack.Contains("UltimateAscent.") && !stack.Contains("UltimateAscent.SmokeTest."))
        {
            Add($"{text.Trim()} at {stack.Trim().Replace('\n', ' ')}");
        }
    }

    public void LogEvent(object sender, LogEventArgs e)
    {
        if ((e.Level & (LogLevel.Error | LogLevel.Fatal)) != 0 && e.Source != null && e.Source.SourceName == UltimateAscent.Plugin.Log.SourceName)
        {
            Add(e.Data?.ToString() ?? "");
        }
    }

    private static void Add(string what)
    {
        lock (seen)
        {
            if (seen.Count < 50)
            {
                seen.Add(what);
            }
        }
    }

    public void Dispose()
    {
    }
}
