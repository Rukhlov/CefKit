using System.Text;
using CefKit.Interop;

namespace CefKit.Native;

/// <summary>
/// Messages to the CEF log (cef_log): the file of <see cref="CefSettings.LogFile"/>, which the sub-processes write to
/// as well; when Chromium logs to a file only, it copies errors to standard error. A message is written only while CEF
/// runs in this process with its logging set up: in the browser process between Initialize and Shutdown, in a render
/// process once CEF has asked for the render process handler (first at OnWebKitInitialized). Before Chromium sets up
/// its logging a message would go to its defaults, on Windows to a debug.log next to the executable.
/// </summary>
internal static unsafe class CefLog
{
    private static volatile bool s_renderProcess;

    /// <summary>
    /// File and line of every message, which Chromium 156 prints as "CefKit:0" (whole paths included): a source path of
    /// the build would be compiled into the assembly.
    /// </summary>
    private static ReadOnlySpan<byte> Source => "CefKit\0"u8;

    /// <summary>
    /// CEF asked for the render process handler: this is a render process past the start-up that sets up logging.
    /// </summary>
    public static void OnRenderProcess() => s_renderProcess = true;

    /// <summary>
    /// Writes a message (Verbose, Info, Warning or Error) unless CEF does not run here, its minimum level is above the
    /// severity or libcef cannot be called. Returns whether CEF took the message. Throws only for another severity.
    /// </summary>
    public static bool Write(CefLogSeverity severity, string message)
    {
        // Chromium's LogSeverity, which cef_log takes (include/base/cef_logging.h); LOG_FATAL (3) ends the process
        var level = severity switch
        {
            CefLogSeverity.Verbose => -1,
            CefLogSeverity.Info => 0,
            CefLogSeverity.Warning => 1,
            CefLogSeverity.Error => 2,
            _ => throw new ArgumentOutOfRangeException(nameof(severity), severity, "A message is Verbose, Info, Warning or Error"),
        };
        if (!(CefRuntime.IsInitialized || s_renderProcess))
        {
            return false;
        }

        try
        {
            // cef_log writes whatever it gets: the minimum level is the caller's check (LOG_IS_ON of CEF's macros)
            if (level < Methods.cef_get_min_log_level())
            {
                return false;
            }

            // A NUL would end the message early
            var text = Encoding.UTF8.GetBytes(message.Replace('\0', ' ') + "\0");
            fixed (byte* source = Source)
            fixed (byte* bytes = text)
            {
                Methods.cef_log((sbyte*)source, 0, level, (sbyte*)bytes);
            }

            return true;
        }
        catch (Exception)
        {
            // Called from catch blocks of callbacks: nothing may throw into CEF
            return false;
        }
    }
}
