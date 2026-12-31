using Archeology.Mining;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Archeology.Artifacts
{
    /// <summary>
    /// Interactive archaeology cleaning workbench. Switches to a top-down inspection camera,
    /// spawns a replaceable <see cref="BrushTool"/> prefab that tracks the cursor with generous
    /// sphere-cast brushing, emits 3D dirt crumbs + dust puffs on every scrub, lets the player
    /// freely rotate the cube in 3D, and triggers a one-time polished shine + star sparkle burst
    /// when all dirt is cleaned off.
    /// </summary>
    public class CleaningStation : MonoBehaviour
    {
        [Header("Placement & Camera")]
        [SerializeField] private Transform itemAnchor;
        [SerializeField] private Transform topDownCameraPoint;
        [SerializeField] private GameObject defaultArtifactPrefab;
        [SerializeField, Min(0.2f)] private float displayScale = 0.55f;
        [SerializeField, Min(1f)] private float cameraTransitionSpeed = 10f;

        [Header("Cube Rotation")]
        [SerializeField, Min(0.05f)] private float mouseRotateSensitivity = 0.35f;
        [SerializeField, Min(10f)] private float keyRotateSpeed = 110f;

        [Header("Brush Tool")]
        [SerializeField] private BrushTool brushPrefab;
        [SerializeField] private LayerMask cleaningRaycastLayers = ~0;

        [Header("Cleaning Feedback")]
        [SerializeField] private Material chipMaterial;
        [SerializeField, Range(4, 30)] private int chipsPerScrub = 6;
        [SerializeField, Range(8, 40)] private int chipsPerClumpRemoved = 16;
        [SerializeField, Min(0.002f)] private float chipMinSize = 0.0055f;
        [SerializeField, Min(0.002f)] private float chipMaxSize = 0.014f;
        [SerializeField, Min(0.005f)] private float dustMinSize = 0.02f;
        [SerializeField, Min(0.005f)] private float dustMaxSize = 0.045f;
        [SerializeField, Range(10, 50)] private int completionSparkleCount = 28;
        [SerializeField, Min(0.01f)] private float sparkleMinSize = 0.05f;
        [SerializeField, Min(0.01f)] private float sparkleMaxSize = 0.12f;
        [SerializeField, Range(0f, 1f)] private float audioVolume = 0.65f;

        public CollectibleArtifact CurrentArtifact => currentArtifact;
        public InventoryItem CurrentItemData => currentItemData;
        public bool HasArtifact => currentArtifact != null;
        public bool IsPlayerCleaning => isPlayerCleaning;

        private float brushCooldownOverride = -1f;

        public void SetBrushCooldown(float seconds)
        {
            brushCooldownOverride = Mathf.Clamp(seconds, 0.05f, 2f);
            if (activeBrush != null)
                activeBrush.SetBrushCooldown(brushCooldownOverride);
        }

        // Global static events so NetworkPlayerAvatar replicates station activity to all players
        public static event System.Action<Vector3, string, bool[]> OnAnyStationPlaced;
        public static event System.Action<Vector3, bool[], Vector3, Vector3, bool, bool> OnAnyStationDirtUpdated;
        public static event System.Action<Vector3, Quaternion> OnAnyStationRotated;
        public static event System.Action<Vector3> OnAnyStationRemoved;

        private CollectibleArtifact currentArtifact;
        private InventoryItem currentItemData;
        public InventoryItem CurrentItem => currentItemData;
        private BrushTool activeBrush;
        private float nextRotSyncTime;
        private Quaternion lastSyncedArtifactRot = Quaternion.identity;

        private bool isPlayerCleaning;
        private int enteredCleaningFrame = -1;
        public static int LastExitedCleaningFrame { get; private set; } = -1;
        private Camera activeCamera;
        private PlayerInventory activeInventory;
        private PlayerMovement activePlayerMovement;
        private PlayerCam activePlayerCam;
        private MoveCamera activeMoveCamera;
        private Mining.Mining activeMining;
        private PlayerInteraction activePlayerInteraction;
        private GameObject hiddenToolHolder;

        private Vector3 savedCamLocalPos;
        private Quaternion savedCamLocalRot;

        // Manual brush stroke tracking
        private bool hasLastScrubPoint;
        private Vector3 lastScrubPoint;
        private float accumulatedScrubDistance;

        // Juice & completion shine state
        private float cubePopTimer;
        private float cubePopDuration = 0.14f;
        private float cubePopAmplitude = 0.05f;
        private bool hasPlayedShineForCurrent;
        private bool isPlayingShine;
        private float shineElapsed;
        private const float ShineDuration = 0.85f;
        private MeshRenderer shineRenderer;
        private Material originalArtifactMaterial;
        private Material runtimeCleanMaterial;
        private Color baseEmissionColor;

        private readonly RaycastHit[] brushHits = new RaycastHit[12];
        private AudioSource audioSource;
        private AudioClip brushClip;
        private AudioClip clumpPopClip;
        private AudioClip completeClip;

        private ParticleSystem chipParticles;
        private ParticleSystem dustParticles;
        private ParticleSystem sparkleParticles;
        private Material runtimeChipFallbackMat;
        private Material runtimeDustMat;
        private Material runtimeSparkleMat;
        private Texture2D softCircleTex;
        private Texture2D starSparkleTex;
        private static Mesh sharedCubeMesh;

        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
        private static readonly int SmoothnessId = Shader.PropertyToID("_Smoothness");
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        private void Awake()
        {
            if (itemAnchor == null)
                itemAnchor = transform.Find("ItemAnchor");

            if (topDownCameraPoint == null)
                topDownCameraPoint = transform.Find("TopDownCameraPoint");

            EnsureAudioSource();
        }

        private void OnDestroy()
        {
            if (isPlayerCleaning)
            {
                ExitCleaningMode(false);
            }

            if (brushClip != null) Destroy(brushClip);
            if (clumpPopClip != null) Destroy(clumpPopClip);
            if (completeClip != null) Destroy(completeClip);
            if (runtimeChipFallbackMat != null) Destroy(runtimeChipFallbackMat);
            if (runtimeDustMat != null) Destroy(runtimeDustMat);
            if (runtimeSparkleMat != null) Destroy(runtimeSparkleMat);
            if (runtimeCleanMaterial != null) Destroy(runtimeCleanMaterial);
            if (softCircleTex != null) Destroy(softCircleTex);
            if (starSparkleTex != null) Destroy(starSparkleTex);
        }

        private void Update()
        {
            UpdateCubePopAndShine();

            if (!isPlayerCleaning || activeCamera == null)
                return;

            UpdateTopDownCamera();
            HandleCubeRotation();
            HandleBrushScrubbing();
            HandleExitInput();
        }

        public bool TryEnterCleaningMode(GameObject playerObj, Camera playerCamera, PlayerInventory inventory)
        {
            return TryEnterCleaningModeWithItem(playerObj, playerCamera, inventory, null);
        }

        public bool TryEnterCleaningModeWithItem(GameObject playerObj, Camera playerCamera, PlayerInventory inventory, InventoryItem chosenItem)
        {
            if (isPlayerCleaning || playerObj == null || playerCamera == null || inventory == null)
                return false;

            if (currentArtifact == null)
            {
                InventoryItem dirtyItem;
                if (chosenItem != null)
                {
                    if (!inventory.RemoveItem(chosenItem))
                        return false;
                    dirtyItem = chosenItem;
                }
                else
                {
                    if (!inventory.TryTakeFirstDirtyItem(out dirtyItem))
                        return false;
                }

                PlaceItem(dirtyItem);
            }

            isPlayerCleaning = true;
            enteredCleaningFrame = Time.frameCount;
            activeCamera = playerCamera;
            activeInventory = inventory;

            activePlayerMovement = playerObj.GetComponent<PlayerMovement>();
            if (activePlayerMovement != null) activePlayerMovement.enabled = false;

            activePlayerInteraction = playerObj.GetComponent<PlayerInteraction>();

            Rigidbody rb = playerObj.GetComponent<Rigidbody>();
            if (rb != null) rb.linearVelocity = Vector3.zero;

            activeMining = playerObj.GetComponent<Mining.Mining>();
            if (activeMining != null)
            {
                activeMining.enabled = false;
                if (activeMining.ToolHoldPoint != null)
                {
                    hiddenToolHolder = activeMining.ToolHoldPoint.gameObject;
                    hiddenToolHolder.SetActive(false);
                }
            }

            activePlayerCam = playerCamera.GetComponent<PlayerCam>();
            if (activePlayerCam != null) activePlayerCam.enabled = false;

            activeMoveCamera = playerCamera.GetComponentInParent<MoveCamera>();
            if (activeMoveCamera != null) activeMoveCamera.enabled = false;

            savedCamLocalPos = playerCamera.transform.localPosition;
            savedCamLocalRot = playerCamera.transform.localRotation;

            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;

            SpawnBrush();
            return true;
        }

        public void ExitCleaningMode(bool returnCubeToInventory)
        {
            if (!isPlayerCleaning)
                return;

            if (returnCubeToInventory && activeInventory != null)
            {
                TryReturnCurrentToInventory(activeInventory);
            }

            DestroyBrush();

            if (activeCamera != null)
            {
                activeCamera.transform.localPosition = savedCamLocalPos;
                activeCamera.transform.localRotation = savedCamLocalRot;
            }

            if (activeMoveCamera != null) activeMoveCamera.enabled = true;
            if (activePlayerCam != null) activePlayerCam.enabled = true;
            if (activePlayerMovement != null) activePlayerMovement.enabled = true;
            if (activeMining != null) activeMining.enabled = true;
            if (activePlayerInteraction != null) activePlayerInteraction.enabled = true;
            if (hiddenToolHolder != null) hiddenToolHolder.SetActive(true);

            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;

            isPlayerCleaning = false;
            LastExitedCleaningFrame = Time.frameCount;
            activeCamera = null;
            activeInventory = null;
            activePlayerMovement = null;
            activePlayerCam = null;
            activeMoveCamera = null;
            activeMining = null;
            activePlayerInteraction = null;
            hiddenToolHolder = null;
        }

        public string GetPromptText(PlayerInventory inventory)
        {
            if (isPlayerCleaning)
            {
                if (currentArtifact == null)
                    return "[Esc] Exit Cleaning Station";

                if (currentArtifact.IsClean)
                    return $"{currentArtifact.DisplayName} is CLEAN!  |  [E] Collect & Exit  |  [Esc] Exit";

                return $"Hold [LMB] Brush Dirt  |  Hold [RMB]+Drag or [WASD] Rotate  |  [E] Take Back  |  [Esc] Exit  ({currentArtifact.RemainingDirtCount}/{currentArtifact.TotalDirtCount} left)";
            }

            if (currentArtifact == null)
            {
                if (inventory != null && inventory.DirtyCount > 0)
                    return "[E] Use Cleaning Station (Place Dirty Cube)";

                return "Cleaning Station (Collect a dirty cube from the dirt mound first)";
            }

            if (currentArtifact.IsClean)
                return $"[E] Inspect / Collect Clean {currentArtifact.DisplayName}";

            return $"[E] Use Cleaning Station ({currentArtifact.RemainingDirtCount}/{currentArtifact.TotalDirtCount} dirt left)";
        }

        private void UpdateTopDownCamera()
        {
            Vector3 targetPos;
            Quaternion targetRot;

            if (topDownCameraPoint != null)
            {
                targetPos = topDownCameraPoint.position;
                targetRot = topDownCameraPoint.rotation;
            }
            else
            {
                Vector3 focus = GetCubeFocusPoint();
                targetPos = focus + new Vector3(0f, 1.35f, -0.14f);
                targetRot = Quaternion.LookRotation((focus - targetPos).normalized, Vector3.forward);
            }

            float t = 1f - Mathf.Exp(-cameraTransitionSpeed * Time.deltaTime);
            activeCamera.transform.position = Vector3.Lerp(activeCamera.transform.position, targetPos, t);
            activeCamera.transform.rotation = Quaternion.Slerp(activeCamera.transform.rotation, targetRot, t);
        }

        private void HandleCubeRotation()
        {
            if (currentArtifact == null)
                return;

            Transform cubeTransform = currentArtifact.transform;
            Vector3 camRight = activeCamera.transform.right;
            Vector3 camUp = activeCamera.transform.up;

            if (Mouse.current != null && Mouse.current.rightButton.isPressed)
            {
                Vector2 delta = Mouse.current.delta.ReadValue();
                if (delta.sqrMagnitude > 0.0001f)
                {
                    cubeTransform.Rotate(camUp, -delta.x * mouseRotateSensitivity, Space.World);
                    cubeTransform.Rotate(camRight, delta.y * mouseRotateSensitivity, Space.World);
                }
            }

            if (Keyboard.current != null)
            {
                float yaw = 0f;
                float pitch = 0f;

                if (Keyboard.current.aKey.isPressed || Keyboard.current.leftArrowKey.isPressed) yaw += 1f;
                if (Keyboard.current.dKey.isPressed || Keyboard.current.rightArrowKey.isPressed) yaw -= 1f;
                if (Keyboard.current.wKey.isPressed || Keyboard.current.upArrowKey.isPressed) pitch += 1f;
                if (Keyboard.current.sKey.isPressed || Keyboard.current.downArrowKey.isPressed) pitch -= 1f;

                if (Mathf.Abs(yaw) > 0.01f)
                    cubeTransform.Rotate(camUp, yaw * keyRotateSpeed * Time.deltaTime, Space.World);

                if (Mathf.Abs(pitch) > 0.01f)
                    cubeTransform.Rotate(camRight, pitch * keyRotateSpeed * Time.deltaTime, Space.World);
            }

            if (Time.time >= nextRotSyncTime && Quaternion.Angle(cubeTransform.localRotation, lastSyncedArtifactRot) > 1.5f)
            {
                nextRotSyncTime = Time.time + 0.066f;
                lastSyncedArtifactRot = cubeTransform.localRotation;
                OnAnyStationRotated?.Invoke(transform.position, lastSyncedArtifactRot);
            }
        }

        private void HandleBrushScrubbing()
        {
            if (Mouse.current == null)
                return;

            Vector2 mousePos = Mouse.current.position.ReadValue();
            Ray ray = activeCamera.ScreenPointToRay(mousePos);

            // 1. Direct raycast for crisp cursor tracking
            int hitCount = Physics.RaycastNonAlloc(ray, brushHits, 5f, cleaningRaycastLayers, QueryTriggerInteraction.Ignore);

            ArtifactDirtPart hitDirt = null;
            RaycastHit dirtHit = default;
            float bestDirtDist = float.MaxValue;

            RaycastHit anyHit = default;
            float bestAnyDist = float.MaxValue;

            for (int i = 0; i < hitCount; i++)
            {
                RaycastHit h = brushHits[i];
                if (h.collider == null)
                    continue;

                if (h.distance < bestAnyDist)
                {
                    bestAnyDist = h.distance;
                    anyHit = h;
                }

                ArtifactDirtPart dirt = h.collider.GetComponent<ArtifactDirtPart>();
                if (dirt != null && !dirt.IsCleaned && h.distance < bestDirtDist)
                {
                    bestDirtDist = h.distance;
                    hitDirt = dirt;
                    dirtHit = h;
                }
            }

            // 2. Generous brush-width SphereCast fallback so sweeping across dirt clumps feels snappy & responsive
            if (hitDirt == null)
            {
                float radius = activeBrush != null ? activeBrush.BrushRadius : 0.065f;
                int sphereHits = Physics.SphereCastNonAlloc(ray, radius, brushHits, 5f, cleaningRaycastLayers, QueryTriggerInteraction.Ignore);
                for (int i = 0; i < sphereHits; i++)
                {
                    RaycastHit h = brushHits[i];
                    if (h.collider == null)
                        continue;

                    ArtifactDirtPart dirt = h.collider.GetComponent<ArtifactDirtPart>();
                    if (dirt != null && !dirt.IsCleaned && h.distance < bestDirtDist)
                    {
                        bestDirtDist = h.distance;
                        hitDirt = dirt;
                        dirtHit = h;
                    }
                }
            }

            bool lmbHeld = Mouse.current.leftButton.isPressed;

            Vector3 brushTargetPoint;
            Vector3 brushTargetNormal;

            if (hitDirt != null)
            {
                brushTargetPoint = dirtHit.point;
                brushTargetNormal = dirtHit.normal;
            }
            else if (bestAnyDist < float.MaxValue)
            {
                brushTargetPoint = anyHit.point;
                brushTargetNormal = anyHit.normal;
            }
            else
            {
                Plane workPlane = new Plane(Vector3.up, GetCubeFocusPoint());
                brushTargetPoint = workPlane.Raycast(ray, out float enter)
                    ? ray.GetPoint(enter)
                    : GetCubeFocusPoint();
                brushTargetNormal = Vector3.up;
            }

            if (activeBrush != null)
            {
                activeBrush.UpdateBrushPose(brushTargetPoint, brushTargetNormal, lmbHeld);
            }

            // Only clean when the player actually moves the brush across the dirt while holding LMB
            if (!lmbHeld || hitDirt == null || activeBrush == null)
            {
                hasLastScrubPoint = false;
                accumulatedScrubDistance = 0f;
                return;
            }

            if (!hasLastScrubPoint)
            {
                lastScrubPoint = dirtHit.point;
                hasLastScrubPoint = true;
                return;
            }

            float frameMove = Vector3.Distance(dirtHit.point, lastScrubPoint);
            lastScrubPoint = dirtHit.point;
            accumulatedScrubDistance += frameMove;

            float requiredDistance = activeBrush.ScrubDistancePerStroke;
            if (accumulatedScrubDistance >= requiredDistance && activeBrush.CanScrubNow)
            {
                accumulatedScrubDistance = 0f;
                activeBrush.ConsumeScrubCooldown();
                MiningHitInfo info = new MiningHitInfo(
                    activeBrush.ScrubPower,
                    1,
                    dirtHit.point,
                    dirtHit.normal,
                    activeBrush.gameObject
                );
                hitDirt.Mine(info);
            }
        }

        private void HandleExitInput()
        {
            if (Keyboard.current == null || Time.frameCount == enteredCleaningFrame)
                return;

            if (Keyboard.current.eKey.wasPressedThisFrame)
            {
                ExitCleaningMode(true);
            }
            else if (Keyboard.current.escapeKey.wasPressedThisFrame)
            {
                ExitCleaningMode(false);
            }
        }

        private Vector3 GetCubeFocusPoint()
        {
            if (currentArtifact != null)
                return currentArtifact.transform.position;

            if (itemAnchor != null)
                return itemAnchor.position + Vector3.up * (displayScale * 0.5f);

            return transform.position + Vector3.up * 1.25f;
        }

        private void SpawnBrush()
        {
            DestroyBrush();

            if (brushPrefab != null)
            {
                activeBrush = Instantiate(brushPrefab, GetCubeFocusPoint() + Vector3.up * 0.25f, Quaternion.identity);
                activeBrush.name = brushPrefab.name;
            }
            else
            {
                GameObject fallback = new GameObject("Brush");
                fallback.transform.position = GetCubeFocusPoint() + Vector3.up * 0.25f;
                activeBrush = fallback.AddComponent<BrushTool>();
            }

            if (activeBrush != null && brushCooldownOverride > 0f)
                activeBrush.SetBrushCooldown(brushCooldownOverride);
        }

        private void DestroyBrush()
        {
            if (activeBrush != null)
            {
                Destroy(activeBrush.gameObject);
                activeBrush = null;
            }
        }

        private void PlaceItem(InventoryItem item)
        {
            currentItemData = item;
            hasPlayedShineForCurrent = item.IsClean;
            isPlayingShine = false;
            cubePopTimer = 0f;

            if (runtimeCleanMaterial != null)
            {
                Destroy(runtimeCleanMaterial);
                runtimeCleanMaterial = null;
            }
            shineRenderer = null;
            originalArtifactMaterial = null;

            Transform parent = itemAnchor != null ? itemAnchor : transform;

            GameObject prefabToUse = item.SourcePrefab;
            if (prefabToUse == null)
            {
                prefabToUse = item.IsDinosaurBone
                    ? Archeology.Prefabs.PrefabRegistry.GetDinoBone(item.DinoSpecies, item.IsRareDinoBone)
                    : Archeology.Prefabs.PrefabRegistry.GetArtifact(item.Rarity);
            }
            GameObject instance;
            if (prefabToUse != null)
            {
                instance = Instantiate(prefabToUse, parent);
            }
            else
            {
                instance = GameObject.CreatePrimitive(PrimitiveType.Cube);
                instance.transform.SetParent(parent, false);
                instance.AddComponent<CollectibleArtifact>();
            }

            float shapeScale = (item.Rarity == ArtifactRarity.Uncommon || item.Rarity == ArtifactRarity.Rare)
                ? displayScale * 0.62f
                : displayScale;
            instance.name = item.DisplayName;
            instance.transform.localPosition = new Vector3(0f, displayScale * 0.6f, 0f);
            instance.transform.localRotation = Quaternion.identity;
            instance.transform.localScale = Vector3.one * shapeScale;

            // Guarantee the artifact's material shows up even if spawned from a fallback primitive
            if (item.ArtifactMaterial != null)
            {
                MeshRenderer renderer = instance.GetComponent<MeshRenderer>();
                if (renderer != null)
                {
                    renderer.sharedMaterial = item.ArtifactMaterial;
                }
            }

            currentArtifact = instance.GetComponent<CollectibleArtifact>();
            if (currentArtifact == null)
            {
                currentArtifact = instance.AddComponent<CollectibleArtifact>();
            }

            // Apply exact rarity/bone appearance (never lost after pickup) and freeze Rigidbody on station
            currentArtifact.SetOnCleaningStation(true);
            if (item.IsDinosaurBone)
                currentArtifact.ConfigureDinosaurBone(item.DinoSpecies, item.DisplayName, enablePhysics: false, isRare: item.IsRareDinoBone);
            else
                currentArtifact.ConfigureRarity(item.Rarity, item.DisplayName, enablePhysics: false);

            // Guarantee dirt clumps use the proper dirt material (never missing/default white)
            Material resolvedDirtMat = item.DirtMaterial != null ? item.DirtMaterial : ResolveDirtChipMaterial();
            if (resolvedDirtMat != null)
            {
                currentArtifact.SetDirtMaterial(resolvedDirtMat);
            }

            currentArtifact.ApplyDirtMask(item.DirtPartRemaining);
            currentArtifact.DirtPartBrushed += OnArtifactDirtPartBrushed;
            currentArtifact.FullyCleaned += OnArtifactFullyCleaned;

            lastSyncedArtifactRot = currentArtifact.transform.localRotation;
            OnAnyStationPlaced?.Invoke(transform.position, item.DisplayName, currentArtifact.CaptureDirtMask());
        }

        /// <summary>
        /// Spawns a replicated cube on this station for remote observers (no local inventory ownership).
        /// </summary>
        public void ApplyNetworkPlace(string displayName, bool[] dirtMask)
        {
            if (currentArtifact != null)
            {
                currentArtifact.DirtPartBrushed -= OnArtifactDirtPartBrushed;
                currentArtifact.FullyCleaned -= OnArtifactFullyCleaned;
                Destroy(currentArtifact.gameObject);
                currentArtifact = null;
            }

            hasPlayedShineForCurrent = false;
            isPlayingShine = false;
            cubePopTimer = 0f;

            ArtifactRarity netRarity = CollectibleArtifact.ParseRarityFromName(displayName);
            DinosaurSpecies netDino = CollectibleArtifact.ParseDinosaurSpeciesFromName(displayName);
            bool netRare = CollectibleArtifact.ParseIsRareDinoBoneFromName(displayName);
            GameObject netPrefab = (netDino != DinosaurSpecies.None
                ? Archeology.Prefabs.PrefabRegistry.GetDinoBone(netDino, netRare)
                : Archeology.Prefabs.PrefabRegistry.GetArtifact(netRarity)) ?? defaultArtifactPrefab;
            Transform parent = itemAnchor != null ? itemAnchor : transform;
            GameObject instance = netPrefab != null
                ? Instantiate(netPrefab, parent)
                : GameObject.CreatePrimitive(PrimitiveType.Cube);

            if (netPrefab == null)
                instance.transform.SetParent(parent, false);

            float netShapeScale = (netRarity == ArtifactRarity.Uncommon || netRarity == ArtifactRarity.Rare)
                ? displayScale * 0.62f
                : displayScale;
            instance.name = string.IsNullOrEmpty(displayName) ? "Relic Cube" : displayName;
            instance.transform.localPosition = new Vector3(0f, displayScale * 0.6f, 0f);
            instance.transform.localRotation = Quaternion.identity;
            instance.transform.localScale = Vector3.one * netShapeScale;

            currentArtifact = instance.GetComponent<CollectibleArtifact>();
            if (currentArtifact == null)
                currentArtifact = instance.AddComponent<CollectibleArtifact>();

            ArtifactRarity parsedRarity = CollectibleArtifact.ParseRarityFromName(instance.name);
            currentArtifact.SetOnCleaningStation(true);
            currentArtifact.ConfigureRarity(parsedRarity, instance.name, enablePhysics: false);

            Material resolvedDirtMat = ResolveDirtChipMaterial();
            if (resolvedDirtMat != null)
                currentArtifact.SetDirtMaterial(resolvedDirtMat);

            currentArtifact.ApplyDirtMask(dirtMask);
            currentArtifact.DirtPartBrushed += OnArtifactDirtPartBrushed;
            currentArtifact.FullyCleaned += OnArtifactFullyCleaned;
            hasPlayedShineForCurrent = currentArtifact.IsClean;

            // Populate InventoryItem so any other player can also clean or pick up this artifact
            MeshRenderer mainRenderer = instance.GetComponent<MeshRenderer>();
            Material mainMat = mainRenderer != null ? mainRenderer.sharedMaterial : null;
            currentItemData = new InventoryItem(instance.name, defaultArtifactPrefab, currentArtifact.CaptureDirtMask(), mainMat, resolvedDirtMat, false, parsedRarity);
        }

        public void ApplyNetworkDirtUpdate(bool[] dirtMask, Vector3 hitPoint, Vector3 hitNormal, bool clumpRemoved, bool fullyCleaned, bool playEffects, bool playSound = false)
        {
            if (currentArtifact == null)
                return;

            currentArtifact.ApplyDirtMask(dirtMask);

            if (!playEffects)
                return;

            EmitBrushParticles(hitPoint, hitNormal, clumpRemoved);
            if (clumpRemoved)
            {
                TriggerCubePop(0.055f, 0.14f);
                if (playSound)
                    PlayClumpPopSound();
            }
            else if (playSound)
            {
                PlayBrushSound();
            }

            if (fullyCleaned && !hasPlayedShineForCurrent)
            {
                hasPlayedShineForCurrent = true;
                TriggerCubePop(0.10f, 0.28f);
                StartCleanShinePulse(currentArtifact);
                EmitCompletionSparkles(currentArtifact.transform.position);
                if (playSound)
                    PlayCompleteChime();
            }
        }

        public void ApplyNetworkRotation(Quaternion localRot)
        {
            if (currentArtifact != null && !isPlayerCleaning)
            {
                currentArtifact.transform.localRotation = localRot;
            }
        }

        public void ApplyNetworkRemove()
        {
            if (currentArtifact != null)
            {
                currentArtifact.DirtPartBrushed -= OnArtifactDirtPartBrushed;
                currentArtifact.FullyCleaned -= OnArtifactFullyCleaned;
                Destroy(currentArtifact.gameObject);
                currentArtifact = null;
            }

            currentItemData = null;
            if (runtimeCleanMaterial != null)
            {
                Destroy(runtimeCleanMaterial);
                runtimeCleanMaterial = null;
            }
            shineRenderer = null;
            originalArtifactMaterial = null;
        }

        private bool TryReturnCurrentToInventory(PlayerInventory inventory)
        {
            if (currentArtifact == null || currentItemData == null)
                return false;

            if (inventory.IsFull)
                return false;

            currentItemData.UpdateDirtState(currentArtifact.CaptureDirtMask());
            currentArtifact.DirtPartBrushed -= OnArtifactDirtPartBrushed;
            currentArtifact.FullyCleaned -= OnArtifactFullyCleaned;

            Destroy(currentArtifact.gameObject);
            currentArtifact = null;

            if (runtimeCleanMaterial != null)
            {
                Destroy(runtimeCleanMaterial);
                runtimeCleanMaterial = null;
            }
            shineRenderer = null;
            originalArtifactMaterial = null;

            inventory.TryAddItem(currentItemData);
            currentItemData = null;
            OnAnyStationRemoved?.Invoke(transform.position);
            return true;
        }

        private void OnArtifactDirtPartBrushed(CollectibleArtifact artifact, Vector3 hitPoint, Vector3 hitNormal, bool clumpRemoved)
        {
            EmitBrushParticles(hitPoint, hitNormal, clumpRemoved);

            if (clumpRemoved)
            {
                TriggerCubePop(0.055f, 0.14f);
                PlayClumpPopSound();
            }
            else
            {
                PlayBrushSound();
            }

            OnAnyStationDirtUpdated?.Invoke(
                transform.position,
                artifact.CaptureDirtMask(),
                hitPoint,
                hitNormal,
                clumpRemoved,
                artifact.IsClean
            );
        }

        private void OnArtifactFullyCleaned(CollectibleArtifact artifact)
        {
            if (hasPlayedShineForCurrent)
                return;

            hasPlayedShineForCurrent = true;
            TriggerCubePop(0.10f, 0.28f);
            StartCleanShinePulse(artifact);
            EmitCompletionSparkles(artifact.transform.position);
            PlayCompleteChime();
        }

        private void TriggerCubePop(float amplitude, float duration)
        {
            cubePopAmplitude = amplitude;
            cubePopDuration = duration;
            cubePopTimer = duration;
        }

        private void StartCleanShinePulse(CollectibleArtifact artifact)
        {
            MeshRenderer renderer = artifact.GetComponent<MeshRenderer>();
            if (renderer == null || renderer.sharedMaterial == null)
                return;

            shineRenderer = renderer;
            originalArtifactMaterial = renderer.sharedMaterial;

            // Temporary per-instance material for the one-time shine sweep; restored on completion
            runtimeCleanMaterial = new Material(originalArtifactMaterial);
            runtimeCleanMaterial.EnableKeyword("_EMISSION");
            baseEmissionColor = runtimeCleanMaterial.HasProperty(EmissionColorId)
                ? runtimeCleanMaterial.GetColor(EmissionColorId)
                : Color.black;

            renderer.material = runtimeCleanMaterial;
            shineElapsed = 0f;
            isPlayingShine = true;
        }

        private void UpdateCubePopAndShine()
        {
            if (currentArtifact != null && cubePopTimer > 0f)
            {
                cubePopTimer -= Time.deltaTime;
                float t = Mathf.Clamp01(cubePopTimer / cubePopDuration);
                float pop = Mathf.Sin(t * Mathf.PI) * cubePopAmplitude;
                currentArtifact.transform.localScale = Vector3.one * (displayScale * (1f + pop));

                if (cubePopTimer <= 0f)
                {
                    currentArtifact.transform.localScale = Vector3.one * displayScale;
                }
            }

            if (isPlayingShine && runtimeCleanMaterial != null)
            {
                shineElapsed += Time.deltaTime;
                float u = Mathf.Clamp01(shineElapsed / ShineDuration);

                if (u >= 1f)
                {
                    // Restore exact original material so no emission or lighting change lingers
                    if (shineRenderer != null && originalArtifactMaterial != null)
                    {
                        shineRenderer.sharedMaterial = originalArtifactMaterial;
                    }
                    Destroy(runtimeCleanMaterial);
                    runtimeCleanMaterial = null;
                    shineRenderer = null;
                    originalArtifactMaterial = null;
                    isPlayingShine = false;
                    return;
                }

                float pulse = Mathf.Sin(u * Mathf.PI);
                float flash = pulse * pulse;
                Color shineTint = new Color(1.0f, 0.93f, 0.68f, 1f) * (flash * 1.45f);

                if (runtimeCleanMaterial.HasProperty(EmissionColorId))
                {
                    runtimeCleanMaterial.SetColor(EmissionColorId, baseEmissionColor + shineTint);
                }
            }
        }

        private void EmitBrushParticles(Vector3 hitPoint, Vector3 hitNormal, bool clumpRemoved)
        {
            Vector3 dir = hitNormal.sqrMagnitude > 0.001f ? hitNormal.normalized : Vector3.up;
            Vector3 spawnPos = hitPoint + dir * 0.02f;
            Quaternion spawnRot = Quaternion.LookRotation(dir);

            EnsureChipParticles();
            if (chipParticles != null)
            {
                chipParticles.transform.position = spawnPos;
                chipParticles.transform.rotation = spawnRot;
                chipParticles.Emit(clumpRemoved ? chipsPerClumpRemoved : chipsPerScrub);
            }

            EnsureDustParticles();
            if (dustParticles != null)
            {
                dustParticles.transform.position = spawnPos;
                dustParticles.transform.rotation = spawnRot;
                dustParticles.Emit(clumpRemoved ? 12 : 5);
            }
        }

        private void EmitCompletionSparkles(Vector3 centerWorldPos)
        {
            EnsureSparkleParticles();
            if (sparkleParticles == null)
                return;

            sparkleParticles.transform.position = centerWorldPos;
            sparkleParticles.Emit(completionSparkleCount);
        }

        private Material ResolveDirtChipMaterial()
        {
            if (chipMaterial != null)
                return chipMaterial;

            if (runtimeChipFallbackMat == null)
            {
                Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                runtimeChipFallbackMat = new Material(shader);
                Color dirtColor = new Color(0.48f, 0.34f, 0.22f, 1f);
                if (runtimeChipFallbackMat.HasProperty(BaseColorId))
                    runtimeChipFallbackMat.SetColor(BaseColorId, dirtColor);
                runtimeChipFallbackMat.color = dirtColor;
            }

            return runtimeChipFallbackMat;
        }

        private void EnsureChipParticles()
        {
            if (chipParticles != null)
                return;

            GameObject psObj = new GameObject("CleaningChipParticles");
            psObj.transform.SetParent(transform, false);
            chipParticles = psObj.AddComponent<ParticleSystem>();

            ParticleSystem.MainModule main = chipParticles.main;
            main.playOnAwake = false;
            main.loop = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.42f, 0.78f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.55f, 1.45f);
            main.startSize = new ParticleSystem.MinMaxCurve(chipMinSize, Mathf.Max(chipMinSize, chipMaxSize));
            main.startRotation3D = true;
            main.startRotationX = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startRotationY = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startRotationZ = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.gravityModifier = 0.85f;
            main.maxParticles = 160;

            ParticleSystem.EmissionModule emission = chipParticles.emission;
            emission.enabled = false;

            ParticleSystem.ShapeModule shape = chipParticles.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 48f;
            shape.radius = 0.05f;

            ParticleSystem.SizeOverLifetimeModule sizeOverLife = chipParticles.sizeOverLifetime;
            sizeOverLife.enabled = true;
            sizeOverLife.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, 1f),
                new Keyframe(0.75f, 0.8f),
                new Keyframe(1f, 0f)
            ));

            ParticleSystemRenderer renderer = psObj.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = ParticleSystemRenderMode.Mesh;
            renderer.mesh = GetSharedCubeMesh();
            renderer.sharedMaterial = ResolveDirtChipMaterial();
        }

        private void EnsureDustParticles()
        {
            if (dustParticles != null)
                return;

            GameObject psObj = new GameObject("CleaningDustParticles");
            psObj.transform.SetParent(transform, false);
            dustParticles = psObj.AddComponent<ParticleSystem>();

            ParticleSystem.MainModule main = dustParticles.main;
            main.playOnAwake = false;
            main.loop = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.3f, 0.6f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.35f, 1.1f);
            main.startSize = new ParticleSystem.MinMaxCurve(dustMinSize, Mathf.Max(dustMinSize, dustMaxSize));
            main.startColor = new Color(0.62f, 0.48f, 0.34f, 0.55f);
            main.gravityModifier = -0.08f;
            main.maxParticles = 128;

            ParticleSystem.EmissionModule emission = dustParticles.emission;
            emission.enabled = false;

            ParticleSystem.ShapeModule shape = dustParticles.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 55f;
            shape.radius = 0.06f;

            ParticleSystem.ColorOverLifetimeModule colorLife = dustParticles.colorOverLifetime;
            colorLife.enabled = true;
            Gradient fade = new Gradient();
            fade.SetKeys(
                new[] { new GradientColorKey(new Color(0.65f, 0.50f, 0.35f), 0f), new GradientColorKey(new Color(0.55f, 0.42f, 0.30f), 1f) },
                new[] { new GradientAlphaKey(0.55f, 0f), new GradientAlphaKey(0f, 1f) }
            );
            colorLife.color = fade;

            ParticleSystem.SizeOverLifetimeModule sizeLife = dustParticles.sizeOverLifetime;
            sizeLife.enabled = true;
            sizeLife.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, 0.5f),
                new Keyframe(1f, 1.4f)
            ));

            ParticleSystemRenderer renderer = psObj.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = ParticleSystemRenderMode.Billboard;
            renderer.sharedMaterial = GetOrCreateDustMaterial();
        }

        private void EnsureSparkleParticles()
        {
            if (sparkleParticles != null)
                return;

            GameObject psObj = new GameObject("CompletionSparkleParticles");
            psObj.transform.SetParent(transform, false);
            sparkleParticles = psObj.AddComponent<ParticleSystem>();

            ParticleSystem.MainModule main = sparkleParticles.main;
            main.playOnAwake = false;
            main.loop = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.45f, 0.95f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.45f, 1.35f);
            main.startSize = new ParticleSystem.MinMaxCurve(sparkleMinSize, Mathf.Max(sparkleMinSize, sparkleMaxSize));
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(1f, 0.96f, 0.72f, 1f),
                new Color(1f, 1f, 1f, 1f)
            );
            main.gravityModifier = -0.15f;
            main.maxParticles = 64;

            ParticleSystem.EmissionModule emission = sparkleParticles.emission;
            emission.enabled = false;

            ParticleSystem.ShapeModule shape = sparkleParticles.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = displayScale * 0.65f;

            ParticleSystem.SizeOverLifetimeModule sizeLife = sparkleParticles.sizeOverLifetime;
            sizeLife.enabled = true;
            sizeLife.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, 0.2f),
                new Keyframe(0.25f, 1.15f),
                new Keyframe(0.65f, 0.85f),
                new Keyframe(1f, 0f)
            ));

            ParticleSystem.ColorOverLifetimeModule colorLife = sparkleParticles.colorOverLifetime;
            colorLife.enabled = true;
            Gradient fade = new Gradient();
            fade.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(new Color(1f, 0.9f, 0.55f), 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.15f), new GradientAlphaKey(0f, 1f) }
            );
            colorLife.color = fade;

            ParticleSystemRenderer renderer = psObj.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = ParticleSystemRenderMode.Billboard;
            renderer.sharedMaterial = GetOrCreateSparkleMaterial();
        }

        private Material GetOrCreateDustMaterial()
        {
            if (runtimeDustMat != null)
                return runtimeDustMat;

            softCircleTex = CreateSoftCircleTexture(32);
            Shader shader = Shader.Find("Sprites/Default") ?? Shader.Find("Universal Render Pipeline/Particles/Unlit");

            runtimeDustMat = new Material(shader);
            runtimeDustMat.mainTexture = softCircleTex;
            return runtimeDustMat;
        }

        private Material GetOrCreateSparkleMaterial()
        {
            if (runtimeSparkleMat != null)
                return runtimeSparkleMat;

            starSparkleTex = CreateStarSparkleTexture(64);
            Shader shader = Shader.Find("Sprites/Default") ?? Shader.Find("Universal Render Pipeline/Particles/Unlit");

            runtimeSparkleMat = new Material(shader);
            runtimeSparkleMat.mainTexture = starSparkleTex;
            return runtimeSparkleMat;
        }

        private static Texture2D CreateSoftCircleTexture(int size)
        {
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            float half = (size - 1) * 0.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = (x - half) / half;
                    float dy = (y - half) / half;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    float alpha = Mathf.Clamp01(1f - dist);
                    alpha *= alpha;
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, alpha));
                }
            }
            tex.Apply();
            return tex;
        }

        private static Texture2D CreateStarSparkleTexture(int size)
        {
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            float half = (size - 1) * 0.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float nx = Mathf.Abs(x - half) / half;
                    float ny = Mathf.Abs(y - half) / half;

                    // Smooth glowing 4-point star with solid bright center
                    float dist = Mathf.Sqrt(nx * nx + ny * ny);
                    float core = Mathf.Clamp01(1f - dist * 2.2f);
                    float rayH = Mathf.Clamp01(1f - ny * 7.5f) * Mathf.Clamp01(1f - nx);
                    float rayV = Mathf.Clamp01(1f - nx * 7.5f) * Mathf.Clamp01(1f - ny);
                    float alpha = Mathf.Clamp01(Mathf.Max(core, Mathf.Max(rayH * rayH, rayV * rayV)));
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, alpha));
                }
            }
            tex.Apply();
            return tex;
        }

        private void EnsureAudioSource()
        {
            if (audioSource == null)
            {
                audioSource = GetComponent<AudioSource>();
                if (audioSource == null)
                {
                    audioSource = gameObject.AddComponent<AudioSource>();
                }
            }

            audioSource.playOnAwake = false;
            audioSource.spatialBlend = 0.8f;
        }

        private void PlayBrushSound()
        {
            EnsureAudioSource();
            if (brushClip == null)
                brushClip = CreateProceduralBrushClip();

            audioSource.pitch = Random.Range(0.95f, 1.22f);
            audioSource.PlayOneShot(brushClip, audioVolume * 0.7f);
        }

        private void PlayClumpPopSound()
        {
            EnsureAudioSource();
            if (clumpPopClip == null)
                clumpPopClip = CreateProceduralClumpPopClip();

            audioSource.pitch = Random.Range(0.92f, 1.12f);
            audioSource.PlayOneShot(clumpPopClip, audioVolume * 0.9f);
        }

        private void PlayCompleteChime()
        {
            EnsureAudioSource();
            if (completeClip == null)
                completeClip = CreateProceduralChimeClip();

            audioSource.pitch = 1f;
            audioSource.PlayOneShot(completeClip, audioVolume * 0.95f);
        }

        private static AudioClip CreateProceduralBrushClip()
        {
            const int sampleRate = 44100;
            const float duration = 0.09f;
            int count = Mathf.CeilToInt(sampleRate * duration);
            float[] samples = new float[count];
            System.Random rng = new System.Random(101);
            float prev = 0f;

            for (int i = 0; i < count; i++)
            {
                float t = (float)i / count;
                float white = (float)(rng.NextDouble() * 2.0 - 1.0);
                float highPass = white - prev * 0.72f;
                prev = white;
                float env = Mathf.Sin(t * Mathf.PI) * Mathf.Exp(-t * 4f);
                samples[i] = Mathf.Clamp(highPass * env * 0.65f, -1f, 1f);
            }

            AudioClip clip = AudioClip.Create("ProceduralBrushScrub", count, 1, sampleRate, false);
            clip.SetData(samples, 0);
            return clip;
        }

        private static AudioClip CreateProceduralClumpPopClip()
        {
            const int sampleRate = 44100;
            const float duration = 0.13f;
            int count = Mathf.CeilToInt(sampleRate * duration);
            float[] samples = new float[count];
            System.Random rng = new System.Random(202);
            float prev = 0f;

            for (int i = 0; i < count; i++)
            {
                float t = (float)i / count;
                float time = i / (float)sampleRate;
                float pop = Mathf.Sin(2f * Mathf.PI * Mathf.Lerp(320f, 520f, t) * time) * Mathf.Exp(-t * 22f) * 0.45f;
                float white = (float)(rng.NextDouble() * 2.0 - 1.0);
                float grit = (white - prev * 0.55f) * Mathf.Exp(-t * 16f) * 0.45f;
                prev = white;
                samples[i] = Mathf.Clamp(pop + grit, -1f, 1f);
            }

            AudioClip clip = AudioClip.Create("ProceduralClumpPop", count, 1, sampleRate, false);
            clip.SetData(samples, 0);
            return clip;
        }

        private static AudioClip CreateProceduralChimeClip()
        {
            const int sampleRate = 44100;
            const float duration = 0.65f;
            int count = Mathf.CeilToInt(sampleRate * duration);
            float[] samples = new float[count];

            // Sparkling 3-note ascending arpeggio (E5 -> G#5 -> B5 -> E6)
            float[] freqs = { 659.25f, 830.61f, 987.77f, 1318.51f };
            float[] starts = { 0.00f, 0.07f, 0.14f, 0.22f };

            for (int i = 0; i < count; i++)
            {
                float time = i / (float)sampleRate;
                float sum = 0f;
                for (int n = 0; n < freqs.Length; n++)
                {
                    float localT = time - starts[n];
                    if (localT < 0f)
                        continue;

                    float env = Mathf.Exp(-localT * 6.5f) * Mathf.Min(1f, localT * 80f);
                    sum += Mathf.Sin(2f * Mathf.PI * freqs[n] * localT) * env * 0.35f;
                }
                samples[i] = Mathf.Clamp(sum, -1f, 1f);
            }

            AudioClip clip = AudioClip.Create("ProceduralCleanSparkleChime", count, 1, sampleRate, false);
            clip.SetData(samples, 0);
            return clip;
        }

        private static Mesh GetSharedCubeMesh()
        {
            if (sharedCubeMesh == null)
            {
                GameObject temp = GameObject.CreatePrimitive(PrimitiveType.Cube);
                sharedCubeMesh = temp.GetComponent<MeshFilter>().sharedMesh;
                Destroy(temp);
            }
            return sharedCubeMesh;
        }
    }
}
