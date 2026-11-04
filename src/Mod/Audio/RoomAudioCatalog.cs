namespace PCExpansion;

/// <summary>Adopted official Sounds loop metadata; this type performs no runtime file access.</summary>
internal static class RoomAudioCatalog
{
    internal sealed class Profile
    {
        internal readonly string Name, Sha256;
        internal readonly int Bytes, Frames;
        internal Profile(string name, string sha256, int bytes, int frames)
        { Name = name; Sha256 = sha256; Bytes = bytes; Frames = frames; }
        internal string FileName => Name + ".ogg";
    }

    // Adopted q6 music / q4 ambience; gains are already baked into the OGG files.
    internal static readonly Profile[] Profiles =
    {
        new("workroom_theme_loop", "85fb8b894646ae1b030ac9af75c9beff66389b6eec3d4e820e2785923d6cbb73", 983158, 3291429),
        new("serverroom_theme_loop", "a0179c2087b555a739f5cd8a231a8702cc94433227270c9057ab4e29edc71330", 916747, 3840000),
        new("collection_theme_loop", "b925073334088174ffcf4cd5a798566e3a8964630bf6dfa02782c8ee8e7ba872", 747194, 2880000),
        new("workroom_loop", "288802b921c5c8b18da50067803f10cafa2fc5c70a6e53564cb06e6aaa5ed3d8", 195541, 720000),
        new("ventilation_loop", "00a10e0a6224319f9dc823395d02d80a7654b0ef3a5ee456e6e5f9985d832391", 194241, 720000),
        new("fan_loop", "3821b7dffe9af5a74acd1955fc622c4484a866c3c49cbaffea1e35c61ec18f25", 205435, 720000)
    };
    internal static bool IsLoop(string name)
    {
        foreach (var profile in Profiles) if (profile.Name == name) return true;
        return false;
    }
}
