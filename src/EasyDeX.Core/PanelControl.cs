using System.Diagnostics;

namespace EasyDeX.Core;

// One shell per session. Losing the heartbeat releases the panel override even
// if the PC exits without stopping scrcpy. Never change keyguard settings.
public static class PanelControl
{
    internal const string Script = """
        help=$(cmd display help 2>&1)
        case "$help" in *power-off*power-reset*|*power-reset*power-off*) ;; *) echo unsupported; exit 1;; esac
        dark=0
        restore() {
          if [ "$dark" = 1 ]; then cmd display power-reset 0 >/dev/null; fi
        }
        trap restore EXIT
        trap 'exit 0' HUP INT TERM
        awake=0
        while read -t 6 tick; do
          state=$(dumpsys power | awk '/^[ \t]*mWakefulness=/{if (!w) w=$1} /^[ \t]*mLastSleepReason=/{r=$1} END{print w,r}')
          case "$state" in
            mWakefulness=Awake*) awake=1; echo ready; continue;;
            mWakefulness=Asleep*|mWakefulness=Dozing*) ;;
            *) echo unknown; continue;;
          esac
          case "$state" in
            *mLastSleepReason=power_button*|*mLastSleepReason=4) ;;
            *) awake=0; echo asleep; continue;;
          esac
          if [ "$awake" != 1 ]; then echo asleep; continue; fi
          awake=0
          input keyevent KEYCODE_WAKEUP >/dev/null || { echo failed; exit 1; }
          sleep 0.35
          if [ "$dark" = 0 ]; then
            dark=1
            cmd display power-off 0 >/dev/null || { echo failed; exit 1; }
            echo dark
          else
            cmd display power-reset 0 >/dev/null || { echo failed; exit 1; }
            dark=0
            echo visible
          fi
        done
        """;

    public static async Task Monitor(Bridge bridge, string serial, Action<string> status, CancellationToken token)
    {
        var info = Bridge.Command(bridge.Adb, ["-s", serial, "shell", "-T", Script.ReplaceLineEndings("\n")]);
        info.RedirectStandardInput = true;
        using var process = Process.Start(info) ?? throw new IOException("Could not start display control.");
        // Android read uses LF even when the Windows host writes to the pipe.
        process.StandardInput.NewLine = "\n";
        var errors = process.StandardError.ReadToEndAsync();
        try
        {
            string? previous = null;
            while (!token.IsCancellationRequested)
            {
                await process.StandardInput.WriteLineAsync("check");
                var state = await process.StandardOutput.ReadLineAsync(token).AsTask().WaitAsync(TimeSpan.FromSeconds(5), token);
                if (state == null) throw new IOException("Phone display control stopped.");
                if (state != previous)
                {
                    switch (state)
                    {
                        case "dark": status("Phone panel off. Press the side button again to show it."); break;
                        case "visible": status("Phone panel restored."); break;
                        case "asleep": status("Phone asleep. Wake and unlock the phone if needed."); break;
                        case "ready" when previous == "asleep": status("Phone awake. Session resumed."); break;
                        case "unknown": case "unsupported": case "failed":
                            throw new IOException("Side-button mode unavailable on this firmware. The stream remains open.");
                    }
                }
                previous = state;
                await Task.Delay(500, token);
            }
        }
        finally
        {
            process.StandardInput.Close();
            try { await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(3)); }
            catch (TimeoutException) { if (!process.HasExited) process.Kill(); }
            await errors;
        }
    }
}
