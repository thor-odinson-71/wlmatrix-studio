using Avalonia.Controls;

namespace MatrixStudio.Desktop.Integration;

internal static class StudioTrayIcon
{
    // Original 32 x 32 RGBA icon, embedded to avoid platform-specific resource paths.
    internal static WindowIcon Create()
    {
        using var stream = new MemoryStream(Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAACAAAAAgCAYAAABzenr0AAABU0lEQVR4nM2XsUoFMRBFt/QDZPwtK0W42tgIYiMiiI2dICJYCDY2Ng8bEcROrBQEFcEfesKp3uiEjZu8jQunuWSzh+ROsV038ywsLU7HoPv5jPXhpEhTgdJNbFkwWKJ0Y1sVDBVNC6wJejfeEPSukyBfYFNQ675tS5AtkL3xjmBoL9InsC/oFdgTuGxF4LIjQb5A4oVf6w4FLlsXuOxUkC9wIqjWgUtBUQeiu41EbVtQ1oErgcuC0bRzgct2BS67E+QLTAQuC0YzOlo7ELjsUZAvkDAe3IFXQVkHgtEMT+pYUNaBZ4HLgtG0W4HLzgSz2f30E/IFPgQuixr/IHDZhaDoBFLGtfmTQDia0VVdC4oEwmuJCvcmcNmNoL5AMJr2JehbV0Vg1A6EJxDcd9iVJ0F9gWA0w3UvguoCuaNp74JmAnPrwDxE2ws0/zX7FwItf8+/AZulNv5qZ625AAAAAElFTkSuQmCC"));
        return new WindowIcon(stream);
    }
}
