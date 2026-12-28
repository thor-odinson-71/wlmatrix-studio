using Avalonia.Controls;

namespace MatrixStudio.Desktop.Integration;

internal static class StudioTrayIcon
{
    // One original 32 x 32 RGBA icon. Windows requires the ICO container;
    // Linux keeps the original PNG.
    internal static WindowIcon Create()
    {
        byte[] png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAACAAAAAgCAYAAABzenr0AAABU0lEQVR4nM2XsUoFMRBFt/QDZPwtK0W42tgIYiMiiI2dICJYCDY2Ng8bEcROrBQEFcEfesKp3uiEjZu8jQunuWSzh+ROsV038ywsLU7HoPv5jPXhpEhTgdJNbFkwWKJ0Y1sVDBVNC6wJejfeEPSukyBfYFNQ675tS5AtkL3xjmBoL9InsC/oFdgTuGxF4LIjQb5A4oVf6w4FLlsXuOxUkC9wIqjWgUtBUQeiu41EbVtQ1oErgcuC0bRzgct2BS67E+QLTAQuC0YzOlo7ELjsUZAvkDAe3IFXQVkHgtEMT+pYUNaBZ4HLgtG0W4HLzgSz2f30E/IFPgQuixr/IHDZhaDoBFLGtfmTQDia0VVdC4oEwmuJCvcmcNmNoL5AMJr2JehbV0Vg1A6EJxDcd9iVJ0F9gWA0w3UvguoCuaNp74JmAnPrwDxE2ws0/zX7FwItf8+/AZulNv5qZ625AAAAAElFTkSuQmCC");
        if (!OperatingSystem.IsWindows())
        {
            using var pngStream = new MemoryStream(png);
            return new WindowIcon(pngStream);
        }
        using var ico = new MemoryStream();
        using (var writer = new BinaryWriter(ico, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            writer.Write((ushort)0); // reserved
            writer.Write((ushort)1); // ICO
            writer.Write((ushort)1); // one directory entry
            writer.Write((byte)32);
            writer.Write((byte)32);
            writer.Write((byte)0); // truecolour
            writer.Write((byte)0);
            writer.Write((ushort)1);
            writer.Write((ushort)32);
            writer.Write((uint)png.Length);
            writer.Write((uint)22); // 6-byte header + 16-byte entry
            writer.Write(png);
        }
        ico.Position = 0;
        return new WindowIcon(ico);
    }
}
