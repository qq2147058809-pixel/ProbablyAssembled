using System;

using UnityEngine;

namespace PCExpansion;

/// <summary>机位状态的小图形；形状与文字共同表达状态，不依赖字体符号。</summary>
internal static class ServerRoomStatusArt
{
    internal enum State { Locked, Empty, Running, Stopped, Leased }

    private static readonly Sprite?[] sprites = new Sprite?[5];
    private static readonly Texture2D?[] textures = new Texture2D?[5];
    private static readonly Color[] colors = {
        new(.396f, .443f, .455f, 1), // 深蓝灰
        new(.608f, .655f, .604f, 1), // 灰绿
        new(.475f, .737f, .616f, 1), // 青绿
        new(.773f, .553f, .408f, 1), // 锈橙
        new(.824f, .702f, .459f, 1)  // 暖黄铜
    };

    internal static Color ColorFor(State state) => colors[(int)state];

    internal static Sprite SpriteFor(State state)
    {
        var index = (int)state;
        if (index < 0 || index >= sprites.Length) throw new ArgumentOutOfRangeException(nameof(state));
        if (UiElements.Alive(sprites[index])) return sprites[index]!;
        // A failed creation may still own native resources; release those before replacing them.
        ReleaseAt(index);
        const int size = 16;
        var pixels = new Color[size * size];
        for (var y = 0; y < size; y++)
        for (var x = 0; x < size; x++)
        {
            var visible = state switch
            {
                State.Locked => (x is 3 or 5 or 10 or 12) && y is >= 3 and <= 12,
                State.Empty => x is >= 2 and <= 13 && y is >= 2 and <= 13 &&
                    (x is <= 4 or >= 11 || y is <= 4 or >= 11),
                State.Running => (x - 7.5f) * (x - 7.5f) + (y - 7.5f) * (y - 7.5f) <= 38f,
                State.Stopped => x is >= 2 and <= 13 && y is >= 2 and <= 13 &&
                    (x is <= 4 or >= 11 || y is <= 4 or >= 11 || y is >= 7 and <= 8 && x is >= 5 and <= 10),
                State.Leased => Math.Abs(x - 7.5f) + Math.Abs(y - 7.5f) <= 6.5f,
                _ => false
            };
            pixels[y * size + x] = visible ? Color.white : Color.clear;
        }
        var texture = textures[index] = new Texture2D(size, size, TextureFormat.RGBA32, false);
        try
        {
            texture.name = "PCExpansion.RackState." + state;
            texture.filterMode = FilterMode.Point;
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.SetPixels(pixels);
            texture.Apply(false, true);
            var sprite = sprites[index] = Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(.5f, .5f),
                100, 0, SpriteMeshType.FullRect, Vector4.zero);
            sprite.name = texture.name;
            UnityEngine.Object.DontDestroyOnLoad(texture);
            UnityEngine.Object.DontDestroyOnLoad(sprite);
            return sprite;
        }
        catch (Exception creationFailure)
        {
            try { ReleaseAt(index); }
            catch (Exception cleanupFailure)
            { throw new AggregateException("机房图标创建失败，原资源仍待清理。", creationFailure, cleanupFailure); }
            throw;
        }
    }

    // All consumers share this bounded cache. The Driver calls Release only
    // after every view has actually released its original roots.
    internal static void Release()
    {
        var cleanup = new OwnedUiCleanup();
        for (var i = 0; i < sprites.Length; i++)
        {
            var index = i;
            cleanup.Run("rack-state." + index, () => ReleaseAt(index));
        }
        cleanup.ThrowIfFailed();
    }

    private static void ReleaseAt(int index)
    {
        var cleanup = new OwnedUiCleanup();
        cleanup.Run("rack-state.sprite", () =>
        {
            if (OwnedUiCleanup.IsAlive(sprites[index])) UnityEngine.Object.Destroy(sprites[index]);
            sprites[index] = null;
        });
        cleanup.Run("rack-state.texture", () =>
        {
            if (OwnedUiCleanup.IsAlive(textures[index])) UnityEngine.Object.Destroy(textures[index]);
            textures[index] = null;
        });
        cleanup.ThrowIfFailed();
    }
}
