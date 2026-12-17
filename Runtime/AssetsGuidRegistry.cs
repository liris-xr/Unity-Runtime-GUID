using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using Object = UnityEngine.Object;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace UnityRuntimeGuid
{
    [Serializable]
    public class AssetsGuidRegistry : ScriptableObject
    {
        private const string BuiltinResourcesPath = "Resources/unity_builtin_extra";
        private const string BuiltinExtraResourcesPath = "Library/unity default resources";

        private const string AssetsGuidRegistryName = "AssetsGuidRegistry";

#if UNITY_EDITOR
        private const string DefaultRegistryFolder = "Assets/Resources";
        private const string DefaultRegistryAssetPath = DefaultRegistryFolder + "/" + AssetsGuidRegistryName + ".asset";

        private static string _registryFolder = DefaultRegistryFolder;

        /// <summary>
        /// The project folder holding the registry, a Resources folder for builds to load it. A registry found in the
        /// default folder, Assets/Resources, is moved there, keeping its GUID.
        /// </summary>
        public static string RegistryFolder
        {
            get => _registryFolder;
            set
            {
                if (_registryFolder == value) return;
                _registryFolder = value;
                _instance = null;
            }
        }

        private static string RegistryAssetPath => RegistryFolder + "/" + AssetsGuidRegistryName + ".asset";
#endif
        
        private static AssetsGuidRegistry _instance;
        
        [SerializeField] private GuidRegistry<AssetGuidRegistryEntry> registry = new();

        public static AssetsGuidRegistry GetOrCreate()
        {
            if (_instance != null)
                return _instance;
            
#if UNITY_EDITOR
            _instance = AssetDatabase.LoadAssetAtPath<AssetsGuidRegistry>(RegistryAssetPath);
            if (_instance != null)
                return _instance;

            CreateFolders(RegistryFolder);

            // Moved, keeping its GUID: the preloaded assets still refer to it.
            if (AssetDatabase.LoadAssetAtPath<AssetsGuidRegistry>(DefaultRegistryAssetPath) != null)
            {
                AssetDatabase.MoveAsset(DefaultRegistryAssetPath, RegistryAssetPath);
                return _instance = AssetDatabase.LoadAssetAtPath<AssetsGuidRegistry>(RegistryAssetPath);
            }

            _instance = CreateInstance<AssetsGuidRegistry>();
            AssetDatabase.CreateAsset(_instance, RegistryAssetPath);
            _instance.AddToPreloadedAssets();
#else
            _instance = Resources.Load<AssetsGuidRegistry>(AssetsGuidRegistryName);
            if (_instance == null)
            {
                Debug.LogWarning("Failed to load assets GUID registry. Using default registry instead.");
                _instance = CreateInstance<AssetsGuidRegistry>();
            }
#endif
            return _instance;
        }

        public bool TryAdd(AssetGuidRegistryEntry guidEntry)
        {
            return registry.TryAdd(guidEntry);
        }

        public void Clear()
        {
            registry.Clear();
        }

        public GuidRegistry<AssetGuidRegistryEntry> Copy()
        {
            return registry.Copy();
        }

        public bool TryGetEntry(Object obj, out AssetGuidRegistryEntry entry)
        {
            return registry.TryGetEntry(obj, out entry);
        }

        public bool Remove(Object obj)
        {
            return registry.Remove(obj);
        }

        /// <summary>
        /// The entry of the asset. An asset created at runtime, or else not in the project, gets a new entry each time,
        /// with a new GUID, kept out of the registry: the registry only holds the project's assets.
        /// </summary>
        public AssetGuidRegistryEntry GetOrCreateEntry(Object obj)
        {
            if (TryGetEntry(obj, out var entry))
                return entry;

#if UNITY_EDITOR
            if (AssetDatabase.Contains(obj))
                return registry.GetOrCreateEntry(obj, CreateEntry);
#endif
            return new AssetGuidRegistryEntry { @object = obj, guid = Guid.NewGuid().ToString("N"), assetBundlePath = "" };
        }
        
        public IEnumerable<AssetGuidRegistryEntry> GetAllEntries()
        {
            return registry.GetAllEntries();
        }

#if UNITY_EDITOR
        /// <summary>
        /// The entry of a project's asset, read from the asset database: read again when the registry is updated, as
        /// renaming or moving the asset changes its path.
        /// </summary>
        public static AssetGuidRegistryEntry CreateEntry(Object asset)
        {
            AssetDatabase.TryGetGUIDAndLocalFileIdentifier(asset, out _, out long localFileId);
            return new AssetGuidRegistryEntry
            {
                @object = asset, guid = GetAssetGuid(asset), assetBundlePath = GetFullAssetBundlePath(asset),
                localFileId = localFileId
            };
        }

        /// <summary>Creates the folder and its missing parents, "Assets/..." folders of the asset database.</summary>
        public static void CreateFolders(string folder)
        {
            if (AssetDatabase.IsValidFolder(folder))
                return;

            var parent = Path.GetDirectoryName(folder)!.Replace('\\', '/');
            CreateFolders(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(folder));
        }

        public void Commit()
        {
            if (AssetDatabase.GetAssetPath(this) != RegistryAssetPath)
            {
                Debug.LogWarningFormat("The asset path of AssetsGuidRegistry is wrong. Expect {0}, get {1}",
                    RegistryAssetPath, AssetDatabase.GetAssetPath(this));
            }

            EditorUtility.SetDirty(this);
        }

        internal void AddToPreloadedAssets()
        {
            var preloadedAssets = PlayerSettings.GetPreloadedAssets().ToList();
            if (preloadedAssets.Contains(this)) return;
            preloadedAssets.Add(this);
            PlayerSettings.SetPreloadedAssets(preloadedAssets.ToArray());
        }
        
        private static string GetAssetGuid(Object asset)
        {
            var path = AssetDatabase.GetAssetPath(asset);
            var isBuiltin = path.Equals(BuiltinResourcesPath) || path.Equals(BuiltinExtraResourcesPath);

            if (isBuiltin)
                return Guid.NewGuid().ToString("N");
            
            // Assets created at runtime have no path, and an empty GUID.
            var guid = AssetDatabase.GUIDFromAssetPath(path);
            return guid.Empty() ? Guid.NewGuid().ToString("N") : Guid.Parse(guid.ToString()).ToString("N");
        }

        private static string GetFullAssetBundlePath(Object asset)
        {
            if (asset == null || !AssetDatabase.Contains(asset))
                return "";

            var path = AssetDatabase.GetAssetPath(asset);

            var prefix = path.Equals(BuiltinResourcesPath) || path.Equals(BuiltinExtraResourcesPath)
                ? "Builtin"
                : "Custom";

            var assetType = asset.GetType().FullName + ", " + asset.GetType().Assembly.GetName().Name;

            return $"{prefix}:{assetType}:{path}:{asset.name}";
        }
#endif
        
        
    }
}