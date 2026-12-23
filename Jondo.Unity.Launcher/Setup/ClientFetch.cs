namespace Jondo.Unity.Launcher.Setup;

/// <summary>
/// The Play page's download without its window: the whole stable client from Ankama's CDN into one folder.
/// Interrupted, the next run keeps what is already right.
/// </summary>
internal static class ClientFetch
{
    public static async Task<int> RunAsync(string directory)
    {
        string root = Path.GetFullPath(directory), version = ClientDownload.Version;
        try
        {
            var manifest = await ClientCdn.ManifestAsync(Http.Shared, version, ClientCdn.HostPlatform, null, default);
            long needed = ClientCdn.SpaceNeeded(ClientCdn.Size(manifest)), free = ClientDownload.FreeSpace(root);
            if (free < needed) throw new SetupException($"The client needs {Format.Bytes(needed)} free on that drive; there are {Format.Bytes(free)}.");

            Console.WriteLine($"Downloading Dofus {version} from Ankama to {root}: {Format.Bytes(ClientCdn.Size(manifest))}.");
            Console.WriteLine($"Ready: {await ClientCdn.FetchAsync(Http.Shared, version, ClientCdn.HostPlatform, root, null, null, default)}");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
    }
}
