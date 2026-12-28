namespace LiminalityV2.Core;

public interface ISharedFileCatalog
{
    bool IsSharedWith(string localUserId, string peerId, string sha256, long size);
}