using System;
using System.Collections.Generic;

namespace SkyCD.Plugin.InternetSource.Magix.Sources;

/// <summary>An open remote catalog connection that lists directories.</summary>
public interface IRemoteCatalogSession : IDisposable
{
    /// <summary>Lists the entries of one directory.</summary>
    /// <param name="path">Absolute directory path inside the remote server.</param>
    /// <returns>The entries reported by the server; directories and files are both included.</returns>
    IReadOnlyList<RemoteEntry> ListDirectory(string path);
}
