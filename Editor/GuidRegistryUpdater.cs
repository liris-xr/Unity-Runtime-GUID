using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

#if UNITY_EDITOR

namespace UnityRuntimeGuid.Editor
{
    public static class GuidRegistryUpdater
    {
        public static IEnumerable<string> GetAllScenePaths(bool forceIncludeActiveScene)
        {
            var activeScenePath = SceneManager.GetActiveScene().path;

            var scenePaths = EditorBuildSettings.scenes
                .Where(s => s.enabled)
                .Select(s => s.path)
                .DefaultIfEmpty(activeScenePath).ToList();

            if (forceIncludeActiveScene && !scenePaths.Contains(activeScenePath))
            {
                scenePaths.Add(activeScenePath);
            }

            return scenePaths;
        }

        public static void UpdateAssetsGuidRegistry(IEnumerable<string> scenePaths)
        {
            if (Application.isPlaying)
                throw new Exception($"Calling {nameof(UpdateAssetsGuidRegistry)} in play mode is not allowed.");

            var assetsGuidRegistry = AssetsGuidRegistry.GetOrCreate();
            var prevAssetsGuid = assetsGuidRegistry.Copy();

            assetsGuidRegistry.Clear();
            assetsGuidRegistry.Commit();

            var assets = new HashSet<Object>();

            for (var i = 0; i < QualitySettings.count; ++i)
            {
                var renderPipelineAsset = QualitySettings.GetRenderPipelineAssetAt(i);
                assets.Add(renderPipelineAsset);
            }

            assets.Add(GraphicsSettings.defaultRenderPipeline);

#if URP_ENABLED
            var urpGlobalSettings = GraphicsSettings.GetSettingsForRenderPipeline<UnityEngine.Rendering.Universal.UniversalRenderPipeline>();
            assets.Add(urpGlobalSettings);
#endif

            var openedScenes = new List<Scene>();
            var openedScenesPath = new List<string>();

            for (var sceneIdx = 0; sceneIdx < SceneManager.sceneCount; sceneIdx++)
            {
                var scene = SceneManager.GetSceneAt(sceneIdx);
                openedScenes.Add(scene);
                openedScenesPath.Add(scene.path);
            }

            foreach (var scenePath in scenePaths)
            {
                bool wasOpened;
                Scene scene;

                if (openedScenesPath.Contains(scenePath))
                {
                    wasOpened = true;
                    scene = openedScenes[openedScenesPath.IndexOf(scenePath)];
                }
                else
                {
                    wasOpened = false;
                    scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Additive);
                }

                // Scene-level assets (lighting data with its lightmaps and light probes, skybox) are referenced by the
                // scene file, not by its GameObjects. A built-in skybox (e.g. Default-Skybox) is not among the file's
                // dependencies.
                var sceneAssets = AssetDatabase.GetDependencies(scenePath, false)
                    .SelectMany(AssetDatabase.LoadAllAssetsAtPath);
                var roots = scene.GetRootGameObjects().Cast<Object>().Concat(sceneAssets).ToList();
                var skybox = GetSkybox(scene);
                if (skybox != null)
                    roots.Add(skybox);
                var dependencies = EditorUtility.CollectDependencies(roots.ToArray());

                foreach (var dependency in dependencies)
                {
                    if (dependency == null)
                        continue;
                    if (dependency.hideFlags == HideFlags.DontSaveInBuild)
                        continue;
                    assets.Add(dependency);
                }

                if (!wasOpened)
                {
                    EditorSceneManager.CloseScene(scene, true);
                }
            }

            // Avoid the asset being re-written because the order in
            // which assets populated can change
            foreach (AssetGuidRegistryEntry entry in prevAssetsGuid.GetAllEntries())
            {
                if (assets.Contains(entry.@object))
                {
                    // Its GUID kept (random for built-in assets), the rest read again: it may have been renamed or moved.
                    var updated = AssetsGuidRegistry.CreateEntry(entry.@object);
                    updated.guid = entry.guid;
                    assetsGuidRegistry.TryAdd(updated);
                }
            }

            foreach (var asset in assets.Where(IsAsset))
            {
                if (asset.GetType().Namespace == typeof(UnityEditor.Editor).Namespace)
                    continue;
                var hasPrevGuid = assetsGuidRegistry.TryGetEntry(asset, out var _);

                if (!hasPrevGuid)
                    assetsGuidRegistry.GetOrCreateEntry(asset);
            }

            assetsGuidRegistry.Commit();
        }

        // The render settings are the active scene's.
        private static Material GetSkybox(Scene scene)
        {
            var activeScene = SceneManager.GetActiveScene();
            SceneManager.SetActiveScene(scene);
            var skybox = RenderSettings.skybox;
            SceneManager.SetActiveScene(activeScene);
            return skybox;
        }

        public static void ClearAssetsGuidRegistry()
        {
            var assetsGuidRegistry = AssetsGuidRegistry.GetOrCreate();
            assetsGuidRegistry.Clear();
            assetsGuidRegistry.Commit();
        }

        [SuppressMessage("ReSharper", "CoVariantArrayConversion")]
        public static void UpdateScenesGuidRegistry(IEnumerable<string> scenePaths)
        {
            if (Application.isPlaying)
                throw new Exception($"Calling {nameof(UpdateScenesGuidRegistry)} in play mode is not allowed.");

            UpdateScenes(scenePaths, scene =>
            {
                var sceneObjects = new List<Object>();

                var sceneObjectsGuidRegistry = SceneGuidRegistry.GetOrCreate(scene);
                var prevSceneObjectsGuid = sceneObjectsGuidRegistry.Copy();
                sceneObjectsGuidRegistry.Clear();

                sceneObjects.AddRange(scene.GetRootGameObjects());
                sceneObjects.AddRange(EditorUtility.CollectDependencies(scene.GetRootGameObjects())
                    .Where(dependency => dependency != null));

                // The order of the objects added is not the same everytime sceneObjects is populated.
                // To SceneGuidRegistry being updated at each bild/playModeStateChanged.
                // 1. Add all objects already in the registry in the same order
                foreach (SceneGuidRegistryEntry entry in prevSceneObjectsGuid.GetAllEntries())
                {
                    if (sceneObjects.Contains(entry.@object))
                    {
                        sceneObjectsGuidRegistry.TryAdd(entry);
                    }
                }

                // 2. Add new objects
                foreach (var sceneObject in sceneObjects.Where(sceneObject => !IsAsset(sceneObject)))
                {
                    if (sceneObject.GetType().Namespace == typeof(UnityEditor.Editor).Namespace)
                        continue;

                    var hasPrevGuid = sceneObjectsGuidRegistry.TryGetEntry(sceneObject, out var _);

                    if (!hasPrevGuid)
                        sceneObjectsGuidRegistry.GetOrCreateEntry(sceneObject);
                }
            });
        }

        public static void ClearScenesGuidRegistry(IEnumerable<string> scenePaths)
        {
            UpdateScenes(scenePaths, scene => SceneGuidRegistry.GetOrCreate(scene).Clear());
        }

        // Updates a scene loaded in the editor in place, and opens any other one beside them. The scenes open are never
        // replaced, so an untitled scene and unsaved changes are kept.
        private static void UpdateScenes(IEnumerable<string> scenePaths, Action<Scene> update)
        {
            foreach (var scenePath in scenePaths)
            {
                var scene = Enumerable.Range(0, SceneManager.sceneCount).Select(SceneManager.GetSceneAt)
                    .FirstOrDefault(s => s.path == scenePath);
                var wasInHierarchy = scene.IsValid();
                var wasLoaded = scene.isLoaded;
                if (!wasLoaded)
                    scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Additive);

                update(scene);
                EditorSceneManager.MarkSceneDirty(scene);
                // An untitled scene would ask where to save it.
                if (!string.IsNullOrEmpty(scene.path))
                    EditorSceneManager.SaveScene(scene);

                if (!wasLoaded)
                    EditorSceneManager.CloseScene(scene, !wasInHierarchy);
            }
        }

        private static bool IsAsset(Object obj)
        {
            return obj != null && AssetDatabase.Contains(obj);
        }
    }
}
#endif