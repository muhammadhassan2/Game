using System;
using System.Reflection;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;

// Keeps the MCP for Unity bridge connected to the local MCP server (http://127.0.0.1:8080).
// It connects when the Editor loads or recompiles, and retries every few seconds while
// disconnected, so restarting the server does not need a click on "Connect".
// Delete this file to go back to connecting manually.
[InitializeOnLoad]
internal static class McpAutoConnect
{
    private const double RetrySeconds = 5.0;
    private static double nextAttempt;
    private static bool connecting;
    private static bool wasConnected;

    static McpAutoConnect()
    {
        nextAttempt = EditorApplication.timeSinceStartup + 1.0;
        EditorApplication.update += Tick;
    }

    private static void Tick()
    {
        if (connecting || EditorApplication.timeSinceStartup < nextAttempt) return;
        nextAttempt = EditorApplication.timeSinceStartup + RetrySeconds;
        if (EditorApplication.isCompiling || EditorApplication.isUpdating) return;
        Connect();
    }

    private static async void Connect()
    {
        connecting = true;
        try
        {
            Type locator = Type.GetType("MCPForUnity.Editor.Services.MCPServiceLocator, MCPForUnity.Editor");
            if (locator == null) return;

            object bridge = locator.GetProperty("Bridge", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
            if (bridge == null) return;

            Type bridgeType = bridge.GetType();
            if (bridgeType.GetProperty("IsRunning")?.GetValue(bridge) is bool running && running)
            {
                wasConnected = true;
                return;
            }

            if (bridgeType.GetMethod("StartAsync", Type.EmptyTypes)?.Invoke(bridge, null) is Task<bool> start)
            {
                bool connected = await start;
                if (connected && !wasConnected) Debug.Log("[McpAutoConnect] Connected to the MCP server.");
                wasConnected = connected;
            }
        }
        catch (Exception)
        {
            // The server is not running yet; try again on the next tick.
        }
        finally
        {
            connecting = false;
        }
    }
}
