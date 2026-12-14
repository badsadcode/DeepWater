namespace DeepWater.Game;

/// <summary>Short messages for the player ("Time compression off: took the helm"). The HUD listens.</summary>
public static class Notifications
{
    public static event Action<string>? Posted;

    public static void Post(string message) => Posted?.Invoke(message);
}
