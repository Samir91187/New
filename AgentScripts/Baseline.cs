using System;
using System.Linq;
using Unity.Cinemachine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

public static class Baseline
{
    const string ProfilePath = "Assets/ShapeVoyage/WorldVolumeProfile.asset";

    public static string Build()
    {
        var scene = SceneManager.GetActiveScene();
        if (!scene.IsValid() || !scene.isLoaded)
            throw new InvalidOperationException("The active scene is not loaded.");

        var pipeline = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
        if (pipeline == null)
            throw new InvalidOperationException("URP is not the active render pipeline.");
        if (!pipeline.supportsHDR)
            throw new InvalidOperationException("HDR is disabled on the active URP asset.");

        QualitySettings.SetQualityLevel(QualitySettings.names.Length - 1, true);

        var camera = Camera.main;
        if (camera == null)
            throw new InvalidOperationException("The scene has no Main Camera.");

        camera.orthographic = true;
        camera.orthographicSize = 5.5f;
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = ShapeVoyage.Palette.CanvasPaper;

        var cameraData = camera.GetComponent<UniversalAdditionalCameraData>();
        if (cameraData == null)
            throw new InvalidOperationException("Main Camera is missing UniversalAdditionalCameraData.");
        cameraData.renderPostProcessing = true;
        cameraData.volumeLayerMask = 1 << 0;

        var brain = camera.GetComponent<CinemachineBrain>();
        if (brain == null)
            brain = camera.gameObject.AddComponent<CinemachineBrain>();

        var focus = GameObject.Find("CameraFocus");
        if (focus == null)
            focus = new GameObject("CameraFocus");
        focus.transform.position = Vector3.zero;

        var rig = GameObject.Find("GameplayCameraRig");
        if (rig == null)
            rig = new GameObject("GameplayCameraRig");
        rig.transform.position = new Vector3(0f, 0f, -10f);
        var virtualCamera = rig.GetComponent<CinemachineCamera>();
        if (virtualCamera == null)
            virtualCamera = rig.AddComponent<CinemachineCamera>();
        virtualCamera.Follow = focus.transform;
        var lens = virtualCamera.Lens;
        lens.ModeOverride = LensSettings.OverrideModes.Orthographic;
        lens.OrthographicSize = 5.5f;
        virtualCamera.Lens = lens;

        var composer = rig.GetComponent<CinemachinePositionComposer>();
        if (composer == null)
            composer = rig.AddComponent<CinemachinePositionComposer>();
        composer.CameraDistance = 10f;
        composer.Damping = new Vector3(0.2f, 0.2f, 0f);

        var lights = UnityEngine.Object.FindObjectsByType<Light2D>(FindObjectsInactive.Include);
        var globalLight = lights.FirstOrDefault(light => light.lightType == Light2D.LightType.Global);
        if (globalLight == null)
        {
            var lightObject = new GameObject("Global Light 2D");
            globalLight = lightObject.AddComponent<Light2D>();
            globalLight.lightType = Light2D.LightType.Global;
        }
        globalLight.color = ShapeVoyage.Palette.CanvasPaper;
        globalLight.intensity = 0.8f;

        var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(ProfilePath);
        if (profile == null)
        {
            profile = ScriptableObject.CreateInstance<VolumeProfile>();
            AssetDatabase.CreateAsset(profile, ProfilePath);
        }

        if (!profile.TryGet(out Tonemapping tonemapping))
            tonemapping = profile.Add<Tonemapping>(true);
        tonemapping.mode.overrideState = true;
        tonemapping.mode.value = TonemappingMode.ACES;

        if (!profile.TryGet(out Bloom bloom))
            bloom = profile.Add<Bloom>(true);
        bloom.threshold.overrideState = true;
        bloom.threshold.value = 0.9f;
        bloom.intensity.overrideState = true;
        bloom.intensity.value = 0.5f;
        bloom.scatter.overrideState = true;
        bloom.scatter.value = 0.7f;
        bloom.tint.overrideState = true;
        bloom.tint.value = ShapeVoyage.Palette.CanvasPaper;

        if (!profile.TryGet(out Vignette vignette))
            vignette = profile.Add<Vignette>(true);
        vignette.intensity.overrideState = true;
        vignette.intensity.value = 0.15f;
        vignette.smoothness.overrideState = true;
        vignette.smoothness.value = 0.7f;
        vignette.color.overrideState = true;
        vignette.color.value = ShapeVoyage.Palette.Ink;

        var volumeObject = GameObject.Find("WorldVolume");
        if (volumeObject == null)
            volumeObject = new GameObject("WorldVolume");
        volumeObject.layer = 0;
        var volume = volumeObject.GetComponent<Volume>();
        if (volume == null)
            volume = volumeObject.AddComponent<Volume>();
        volume.enabled = true;
        volume.isGlobal = true;
        volume.weight = 1f;
        volume.sharedProfile = profile;

        var canvasObject = GameObject.Find("GameCanvas");
        if (canvasObject == null)
            canvasObject = new GameObject("GameCanvas", typeof(RectTransform), typeof(Canvas));
        var canvas = canvasObject.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        var scaler = canvasObject.GetComponent<UnityEngine.UI.CanvasScaler>();
        if (scaler == null)
            scaler = canvasObject.AddComponent<UnityEngine.UI.CanvasScaler>();
        scaler.uiScaleMode = UnityEngine.UI.CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        if (canvasObject.GetComponent<UnityEngine.UI.GraphicRaycaster>() == null)
            canvasObject.AddComponent<UnityEngine.UI.GraphicRaycaster>();

        var backdrop = canvasObject.transform.Find("Backdrop");
        if (backdrop == null)
        {
            var backdropObject = new GameObject("Backdrop", typeof(RectTransform), typeof(UnityEngine.UI.Image));
            backdropObject.transform.SetParent(canvasObject.transform, false);
            backdrop = backdropObject.transform;
        }
        var backdropRect = (RectTransform)backdrop;
        backdropRect.anchorMin = Vector2.zero;
        backdropRect.anchorMax = Vector2.one;
        backdropRect.offsetMin = Vector2.zero;
        backdropRect.offsetMax = Vector2.zero;
        var backdropImage = backdrop.GetComponent<UnityEngine.UI.Image>();
        backdropImage.color = ShapeVoyage.Palette.CanvasPaper;
        backdropImage.raycastTarget = false;
        backdrop.SetAsFirstSibling();

        var eventSystems = UnityEngine.Object.FindObjectsByType<EventSystem>(FindObjectsInactive.Include);
        if (eventSystems.Length > 1)
            throw new InvalidOperationException("The scene contains more than one EventSystem.");
        EventSystem eventSystem;
        if (eventSystems.Length == 0)
        {
            var eventSystemObject = new GameObject("EventSystem", typeof(EventSystem));
            eventSystem = eventSystemObject.GetComponent<EventSystem>();
        }
        else
        {
            eventSystem = eventSystems[0];
        }
        var inputModule = eventSystem.GetComponent<InputSystemUIInputModule>();
        if (inputModule == null)
            inputModule = eventSystem.gameObject.AddComponent<InputSystemUIInputModule>();
        inputModule.AssignDefaultActions();

        var gameCanvas = GameObject.Find("GameCanvas");
        if (gameCanvas == null)
            throw new InvalidOperationException("The scene has no GameCanvas.");
        if (gameCanvas.GetComponent<ShapeVoyage.ShapeVoyageGame>() == null)
            Undo.AddComponent<ShapeVoyage.ShapeVoyageGame>(gameCanvas);

        var scenePath = scene.path;
        EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(scenePath, true) };
        EditorUtility.SetDirty(profile);
        AssetDatabase.SaveAssets();
        EditorSceneManager.MarkSceneDirty(scene);
        if (!EditorSceneManager.SaveScene(scene))
            throw new InvalidOperationException($"Failed to save scene '{scene.path}'.");

        return $"Baseline saved. Camera: {virtualCamera.name}; Volume: {ProfilePath}; quality: {QualitySettings.names[QualitySettings.GetQualityLevel()]}; Canvas/EventSystem ready.";
    }
}
