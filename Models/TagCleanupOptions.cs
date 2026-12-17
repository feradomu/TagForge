namespace CueForge.Models;

public sealed record TagCleanupOptions(
    bool RemoveWebsites = true,
    bool RemoveEmail = true,
    bool RemovePhones = true,
    bool RemoveSocialHandles = true,
    bool RemoveDownloadAndTorrentMarkers = true,
    bool RemovePoolAnnotations = true);
