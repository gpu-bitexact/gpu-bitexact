namespace BitExact.Vulkan;

/// <summary>
/// The drivers' on-disk pipeline caches, for test tools that compile many
/// shader variants (each new module adds to the cache, and nothing is ever
/// read back). Call before the first <see cref="VkContext"/> of the process:
/// drivers read these variables when they are loaded.
/// <list type="bullet">
///   <item>NVIDIA: <c>__GL_SHADER_DISK_CACHE_PATH</c> moves its cache. On Windows
///     (610.74), Vulkan pipelines go to %LOCALAPPDATA%\NVIDIA\GLCache, and a path
///     that does not exist disables it: nothing is written.
///     <c>__GL_SHADER_DISK_CACHE=0</c> had no effect there (it is documented for
///     Linux). <c>__GL_SHADER_DISK_CACHE_SIZE</c> (bytes) capped a redirected
///     cache: 150000 held it at 126 kB over six new modules, against 397 kB
///     after four without it.</item>
///   <item>Mesa (lavapipe, RADV, ANV): <c>MESA_SHADER_CACHE_DISABLE</c> /
///     <c>MESA_SHADER_CACHE_DIR</c>. lavapipe on Windows wrote nothing either way.</item>
///   <item>AMD's Windows driver: no known variable. It fills preallocated files in
///     %LOCALAPPDATA%\AMD\VkCache (tens of MB here).</item>
/// </list>
/// Applications should keep the caches (they save compile time at start-up).
/// </summary>
public static class DriverShaderCache
{
    /// <summary>Turns the caches off: the documented switches, plus an NVIDIA cache
    /// path that does not exist (a directory under the system temp folder with a
    /// fresh random name, never created).</summary>
    public static void Disable()
    {
        string missing = Path.Combine(Path.GetTempPath(), "no-driver-shader-cache-" + Guid.NewGuid().ToString("N"), "x");
        Environment.SetEnvironmentVariable("__GL_SHADER_DISK_CACHE_PATH", missing);
        Environment.SetEnvironmentVariable("__GL_SHADER_DISK_CACHE", "0");
        Environment.SetEnvironmentVariable("MESA_SHADER_CACHE_DISABLE", "true");
    }

    /// <summary>Moves the caches to <paramref name="dir"/> (created if needed). With
    /// <paramref name="maxBytes"/>, NVIDIA's cache stays under that size
    /// (<c>__GL_SHADER_DISK_CACHE_SIZE</c>, bytes; measured to cap it on Windows,
    /// 610.74) and Mesa's too (<c>MESA_SHADER_CACHE_MAX_SIZE</c>).</summary>
    public static void Redirect(string dir, long? maxBytes = null)
    {
        Directory.CreateDirectory(dir);
        Environment.SetEnvironmentVariable("__GL_SHADER_DISK_CACHE_PATH", dir);
        Environment.SetEnvironmentVariable("MESA_SHADER_CACHE_DIR", dir);
        if (maxBytes is long m)
        {
            Environment.SetEnvironmentVariable("__GL_SHADER_DISK_CACHE_SIZE", m.ToString());
            Environment.SetEnvironmentVariable("MESA_SHADER_CACHE_MAX_SIZE", $"{Math.Max(1, m >> 20)}M");
        }
    }

    /// <summary>Applies a command-line choice: "off" (<see cref="Disable"/>), "keep"
    /// (the driver defaults), or a directory (<see cref="Redirect"/>).</summary>
    public static string Apply(string? choice)
    {
        switch (choice ?? "off")
        {
            case "keep": return "driver shader caches: driver defaults";
            case "off": Disable(); return "driver shader caches: off (NVIDIA, Mesa)";
            default: Redirect(choice!); return $"driver shader caches: in {choice}";
        }
    }
}
