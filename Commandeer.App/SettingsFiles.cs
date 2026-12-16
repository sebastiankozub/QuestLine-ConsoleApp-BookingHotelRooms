using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.Json;

namespace Commandeer.App;

/// <summary>
/// The settings files of <see cref="AppBuilder.AddSettingsFile"/> as one configuration source, placed before the
/// command line when the builder starts (P8, design D50). A file is added to this source's one provider, not to
/// <see cref="AppBuilder.Configuration"/>'s sources, so the configuration does not rebuild its providers and a value
/// the app set through the indexer before the file stays.
/// </summary>
/// <remarks>
/// <see cref="ConfigurationManager"/> rebuilds every provider when its sources change (inserting a source among them
/// does), which forgets the values set through its indexer; adding files here avoids that. Among the files a later
/// one wins. When the app itself changes the sources, <see cref="Build"/> hands back the same provider and its
/// <see cref="SettingsFilesProvider.Load"/> restores the files' values, without reading them again.
/// </remarks>
internal sealed class SettingsFilesSource : IConfigurationSource
{
    /// <summary>The one provider that holds the files' values.</summary>
    internal SettingsFilesProvider Provider { get; } = new();

    /// <summary>Returns <see cref="Provider"/>, the same instance every time.</summary>
    /// <param name="builder">The configuration being built; not used.</param>
    /// <returns><see cref="Provider"/>.</returns>
    public IConfigurationProvider Build(IConfigurationBuilder builder) => Provider;
}

/// <summary>
/// Holds the values of the settings files in <see cref="SettingsFilesSource"/>: each file is read once, when it is
/// added, and its values are laid over those of the earlier files.
/// </summary>
internal sealed class SettingsFilesProvider : ConfigurationProvider
{
    private readonly Dictionary<string, string?> _files = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Reads the JSON file of <paramref name="source"/> now and lays its values over the earlier files'. A file that
    /// cannot be read adds nothing.
    /// </summary>
    /// <param name="source">The file's source, its file provider already resolved.</param>
    /// <param name="builder">The configuration the file goes into, for its file defaults.</param>
    /// <exception cref="FileNotFoundException">The file is missing and not optional.</exception>
    /// <exception cref="InvalidDataException">The file is not valid JSON.</exception>
    internal void Add(JsonConfigurationSource source, IConfigurationBuilder builder)
    {
        foreach (var (key, value) in Read(source, builder))
        {
            _files[key] = value;
            Data[key] = value;
        }

        OnReload();
    }

    /// <summary>
    /// Sets the values back to the files' values, as when the configuration rebuilds this provider; the files are not
    /// read again.
    /// </summary>
    public override void Load() => Data = new Dictionary<string, string?>(_files, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Reads the JSON file of <paramref name="source"/> once, with .NET's own JSON provider, so a file that cannot be
    /// read throws before it goes anywhere. Used by <see cref="Add"/> and by <see cref="AppBuilder.AddSettingsFile"/>
    /// when the app removed <see cref="SettingsFilesSource"/>.
    /// </summary>
    /// <remarks>
    /// The JSON provider made here, and the <see cref="Microsoft.Extensions.FileProviders.PhysicalFileProvider"/> that
    /// <see cref="FileConfigurationSource.ResolveFileProvider"/> made for the source, are not disposed: the file is read
    /// once with reload off, so no watcher runs and no file stays open. Turning reload on would need disposing them.
    /// </remarks>
    /// <param name="source">The file's source, its file provider already resolved.</param>
    /// <param name="builder">The configuration the file goes into, for its file defaults.</param>
    /// <returns>The file's values, by configuration key; none for a missing optional file.</returns>
    /// <exception cref="FileNotFoundException">The file is missing and not optional.</exception>
    /// <exception cref="InvalidDataException">The file is not valid JSON.</exception>
    internal static IDictionary<string, string?> Read(JsonConfigurationSource source, IConfigurationBuilder builder)
    {
        source.EnsureDefaults(builder);
        var file = new SettingsFile(source);
        file.Load();
        return file.Values;
    }

    /// <summary>One JSON file, read by .NET's own JSON provider, with its values open to
    /// <see cref="SettingsFilesProvider"/>.</summary>
    /// <param name="source">The file's source.</param>
    private sealed class SettingsFile(JsonConfigurationSource source) : JsonConfigurationProvider(source)
    {
        /// <summary>The file's values, by configuration key.</summary>
        internal IDictionary<string, string?> Values => Data;
    }
}
