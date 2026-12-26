using UnityEngine;

public enum GameMode : byte { FreeForAll, TeamDeathmatch }

// The teams there are. 0 = no team. For more teams, add a name and a colour.
public static class Teams
{
    private static readonly string[] Names = { "None", "Red", "Blue" };
    private static readonly Color[] Colors = { new(0.45f, 1f, 0.5f), new(1f, 0.38f, 0.33f), new(0.4f, 0.68f, 1f) };   // the first is for allies without a team

    public static int Count => Names.Length - 1;
    public static bool Exists(int team) => team >= 1 && team <= Count;
    public static string Name(int team) => Names[Exists(team) ? team : 0];
    public static Color ColorOf(int team) => Colors[Exists(team) ? team : 0];
    public static string Colored(int team, string text) => $"<color=#{ColorUtility.ToHtmlStringRGB(ColorOf(team))}>{text}</color>";
}
