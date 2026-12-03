using System;
using UnityEngine;
using Object = UnityEngine.Object;

namespace UnityRuntimeGuid
{
    [Serializable]
    public abstract class GuidRegistryEntry
    {
        [SerializeField] public Object @object;
        [SerializeField] public string guid;
    }

    [Serializable]
    public class AssetGuidRegistryEntry : GuidRegistryEntry
    {
        [SerializeField] public string assetBundlePath;

        // The asset within its file (Unity's local file id), told apart from the other sub-assets of the file (e.g. the
        // meshes of a model): 0 if unknown.
        [SerializeField] public long localFileId;
    }

    [Serializable]
    public class SceneGuidRegistryEntry : GuidRegistryEntry
    {
    }
}