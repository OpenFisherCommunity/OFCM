using System.Text;
using System.Text.RegularExpressions;

namespace Rf4.Ofcm.Core;

/// <summary>Choose stable authoring keys once, before a scene is exported. Never allocates a build index.</summary>
public static class MapAuthoring
{
    public static (string ContentId, string SceneName, string ScenePath, string NavigationKey)
        CreateIdentity(string modId, string localKey)
    {
        if (!Regex.IsMatch(modId, @"\A[a-z0-9][a-z0-9_.-]{2,127}\z") ||
            !Regex.IsMatch(localKey, @"\A[a-z0-9][a-z0-9_-]*\z"))
            throw new ArgumentException("Use a lowercase OFCM mod id and a permanent local map key (letters, digits, '-' or '_').");
        // Escape separators too. foo.bar, foo_bar and foo-bar must never converge on one Unity name.
        var full = modId + ".map." + localKey;
        var name = new StringBuilder();
        foreach (var ch in full)
            if (ch is >= 'a' and <= 'z' or >= '0' and <= '9') name.Append(ch);
            else name.Append('_').Append(((int)ch).ToString("x2"));
        var scene = "level_ofcm_" + name;
        if (full.Length > 256 || scene.Length > 255)
            throw new ArgumentException("Choose a shorter key for the Unity scene filename.");
        return (full,scene,"Assets/Levels/"+scene+"/"+scene+".unity","nav_ofcm_"+name);
    }
}
