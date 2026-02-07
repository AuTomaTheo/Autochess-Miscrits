using System;
using System.IO;
using System.Text;

namespace AutoChessGame.Engine;

/// <summary>Simple file-based debug logger for tracing 3D picking and drag-drop issues.</summary>
public static class DebugLogger
{
    private static readonly object _lock = new();
    private static StreamWriter? _writer;
    private static bool _enabled = true;

    public static void Initialize(string logPath = "debug_picking.log")
    {
        lock (_lock)
        {
            try
            {
                _writer?.Close();
                // Write to project root directory (same folder as .exe)
                string fullPath = Path.GetFullPath(logPath);
                _writer = new StreamWriter(fullPath, append: false, Encoding.UTF8);
                _writer.AutoFlush = true;
                Log("=== Debug Logger Initialized ===");
                Log($"Log file: {fullPath}");
            }
            catch (Exception ex)
            {
                _enabled = false;
                System.Diagnostics.Debug.WriteLine($"Failed to initialize debug logger: {ex.Message}");
            }
        }
    }

    public static void Log(string message)
    {
        if (!_enabled) return;
        lock (_lock)
        {
            try
            {
                var timestamp = DateTime.Now.ToString("HH:mm:ss.fff");
                _writer?.WriteLine($"[{timestamp}] {message}");
            }
            catch { }
        }
    }

    public static void Close()
    {
        lock (_lock)
        {
            _writer?.Close();
            _writer = null;
        }
    }
}
