using Supabase;
using AutoChessGame.Engine;

namespace AutoChessGame.Networking;

/// <summary>
/// Wrapper for Supabase client. Handles initialization and provides access to Supabase services.
/// </summary>
public static class SupabaseClient
{
    private static Client? _instance;
    private const string SupabaseUrl = "https://erqbpwlqbkdxvegcbfmn.supabase.co";
    private const string SupabaseKey = "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJpc3MiOiJzdXBhYmFzZSIsInJlZiI6ImVycWJwd2xxYmtkeHZlZ2NiZm1uIiwicm9sZSI6ImFub24iLCJpYXQiOjE3NzAxMjMxNzcsImV4cCI6MjA4NTY5OTE3N30.xrIVdpzPaMHNygibVpAAF2Fi8ftHAzoeXBmF-Stus78";

    public static Client Instance
    {
        get
        {
            if (_instance == null)
            {
                var options = new SupabaseOptions
                {
                    AutoConnectRealtime = false // We'll enable this later if needed
                };
                _instance = new Client(SupabaseUrl, SupabaseKey, options);
                DebugLogger.Log("Supabase client initialized");
            }
            return _instance;
        }
    }

    public static bool IsInitialized => _instance != null;
}
