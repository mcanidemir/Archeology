using System.Collections.Generic;
using Archeology.Artifacts;
using Archeology.Debugging;
using Archeology.Shop;
using Archeology.UI;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace Archeology.Mining
{
    /// <summary>
    /// Attaches a safety climbing rope around the player's waist whenever they enter a
    /// <see cref="DiggableDirtPatch"/> excavation pit. When there is no dirt beneath the player
    /// (e.g. down at bedrock or in a deep shaft), holding [F] reels the player smoothly up the
    /// rope back to the pit rim.
    /// </summary>
    public class DigPitRopeSystem : MonoBehaviour
    {
        [Header("Rope Climbing (Unlocked via Tool Upgrades Shop)")]
        [SerializeField, Min(0)] private int ropeLevel = 0;
        [SerializeField, Min(1f)] private float climbSpeed = 11.0f;
        [SerializeField, Min(0.5f)] private float rimPullSpeed = 6.5f;
        [SerializeField, Min(0.1f)] private float ropeWidth = 0.055f;

        public static DigPitRopeSystem Instance { get; private set; }
        public int RopeLevel => ropeLevel;
        public bool IsRopeUnlocked => ropeLevel > 0;

        public void SetRopeLevel(int level)
        {
            ropeLevel = Mathf.Clamp(level, 0, 3);
            climbSpeed = ropeLevel == 1 ? 11.0f : (ropeLevel == 2 ? 17.0f : 25.0f);
            if (ropeLevel <= 0)
            {
                if (isClimbing) StopClimbing();
                SetRopeVisualsActive(false);
                if (fixedHoistRoot != null) fixedHoistRoot.SetActive(false);
                if (promptRoot != null) promptRoot.SetActive(false);
            }
            else if (hoistPatch != null && fixedHoistRoot != null)
            {
                fixedHoistRoot.SetActive(true);
            }
        }

        private PlayerMovement playerMovement;
        private PlayerInteraction playerInteraction;
        private DiggableDirtPatch[] cachedPatches;
        private float nextPatchRefreshTime;

        private DiggableDirtPatch activePatch;
        private DiggableDirtPatch hoistPatch;
        private bool inDigZone;
        private bool canClimbNow;
        private bool isClimbing;
        private Vector3 winchDrumPos;
        private Vector3 rimAnchorPos;
        private Vector3 rimLandingPos;
        private float pitTopY;

        // Visuals
        private GameObject waistBeltRoot;
        private MeshRenderer[] waistBeltRenderers;
        private LineRenderer ropeLine;
        private GameObject fixedHoistRoot;
        private Material ropeMat;
        private Material woodMat;
        private Material brassMat;

        // Audio
        private AudioSource audioSource;
        private AudioClip ropePullClip;
        private float nextPullSoundTime;

        // Minimal HUD prompt
        private GameObject promptRoot;
        private Text promptText;
        private Image promptBg;

        private const int MaxWrapPoints = 24;
        private readonly List<Vector3> ropeWrapPoints = new List<Vector3>(MaxWrapPoints);
        private readonly List<Vector3> renderedRopePoints = new List<Vector3>(64);
        private readonly RaycastHit[] raycastBuffer = new RaycastHit[16];
        private readonly Collider[] overlapBuffer = new Collider[8];

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AutoAttachToLocalPlayer()
        {
            PlayerMovement pm = FindFirstObjectByType<PlayerMovement>();
            if (pm != null && pm.GetComponent<DigPitRopeSystem>() == null)
            {
                pm.gameObject.AddComponent<DigPitRopeSystem>();
            }
        }

        private void Awake()
        {
            Instance = this;
            playerMovement = GetComponent<PlayerMovement>();
            playerInteraction = GetComponent<PlayerInteraction>();

            BuildRopeVisuals();
            BuildPromptUI();
            BuildProceduralPullAudio();
            SetRopeVisualsActive(false);
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (playerMovement != null && isClimbing)
                playerMovement.SetClimbingRope(false);

            if (fixedHoistRoot != null) Destroy(fixedHoistRoot);
            if (ropeLine != null) Destroy(ropeLine.gameObject);
            if (waistBeltRoot != null) Destroy(waistBeltRoot);
            if (promptRoot != null) Destroy(promptRoot.transform.root.gameObject);
            if (ropeMat != null) Destroy(ropeMat);
            if (woodMat != null) Destroy(woodMat);
            if (brassMat != null) Destroy(brassMat);
            if (ropePullClip != null) Destroy(ropePullClip);
        }

        private void Update()
        {
            if (playerMovement == null)
                return;

            // Rope is locked until purchased at the Yellow Tool Upgrades Shop!
            if (ropeLevel <= 0)
            {
                if (isClimbing) StopClimbing();
                SetRopeVisualsActive(false);
                if (fixedHoistRoot != null && fixedHoistRoot.activeSelf) fixedHoistRoot.SetActive(false);
                if (promptRoot != null && promptRoot.activeSelf) promptRoot.SetActive(false);
                return;
            }

            RefreshPatchesIfNeeded();
            EvaluateDigZoneState();

            bool gameplayLocked = Cursor.lockState == CursorLockMode.Locked &&
                                  !ShopUI.IsAnyShopOpen &&
                                  !CustomizationUI.IsOpen &&
                                  !ArtifactPickerUI.IsOpen &&
                                  !InventoryUI.IsOpen &&
                                  !CheatMenu.IsOpen &&
                                  !CoopChatUI.IsTyping &&
                                  (playerInteraction == null || !playerInteraction.IsInCleaningMode);

            bool holdingClimb = gameplayLocked && Keyboard.current != null && Keyboard.current.cKey.isPressed;

            if (inDigZone && (canClimbNow || isClimbing) && holdingClimb)
            {
                if (!isClimbing)
                {
                    isClimbing = true;
                    playerMovement.SetClimbingRope(true);
                }

                PerformRopeClimb(Mathf.Min(Time.deltaTime, 0.05f));
            }
            else if (isClimbing)
            {
                StopClimbing();
            }

            UpdateRopeVisuals();
            UpdatePromptUI(gameplayLocked);
        }

        private void StopClimbing()
        {
            isClimbing = false;
            if (playerMovement != null)
                playerMovement.SetClimbingRope(false);
        }

        private void PerformRopeClimb(float dt)
        {
            // Feet are ~1.0m below Player transform.position (CharacterController height = 2.0)
            float feetY = transform.position.y - 1.0f;
            float targetTopFeetY = pitTopY + 0.18f;

            Vector3 moveDelta;

            // 1. If the rope is wrapped around dirt corners/tunnel bends, reel directly to the last bend first!
            if (ropeWrapPoints.Count > 0)
            {
                Vector3 nextBend = ropeWrapPoints[ropeWrapPoints.Count - 1];
                Vector3 toBend = nextBend - transform.position;
                float distToBend = toBend.magnitude;

                if (distToBend <= 0.70f)
                {
                    ropeWrapPoints.RemoveAt(ropeWrapPoints.Count - 1);
                    moveDelta = Vector3.zero;
                }
                else
                {
                    moveDelta = (toBend / distToBend) * Mathf.Min(climbSpeed * dt, distToBend);
                }
            }
            else if (feetY < targetTopFeetY)
            {
                // 2. Clear line to the fixed pulley hinge: reel directly toward the pulley hinge (upward AND inward)!
                Vector3 hingeTarget = new Vector3(rimAnchorPos.x, rimAnchorPos.y - 0.35f, rimAnchorPos.z);
                Vector3 toHinge = hingeTarget - transform.position;
                float distToHinge = toHinge.magnitude;

                if (distToHinge > 0.05f)
                {
                    Vector3 dir = toHinge / distToHinge;
                    // Guarantee steady upward progress even from far across the pit
                    if (dir.y < 0.35f)
                    {
                        dir.y = 0.35f;
                        dir.Normalize();
                    }
                    moveDelta = dir * Mathf.Min(climbSpeed * dt, distToHinge);
                }
                else
                {
                    moveDelta = Vector3.up * (climbSpeed * dt);
                }
            }
            else
            {
                // 3. Reached the hoist hinge at the rim: step smoothly out onto the open South Staging Plaza!
                Vector3 toLandingXZ = new Vector3(rimLandingPos.x - transform.position.x, 0f, rimLandingPos.z - transform.position.z);
                float distXZ = toLandingXZ.magnitude;
                if (distXZ <= 0.35f)
                {
                    StopClimbing();
                    return;
                }

                Vector3 step = (toLandingXZ / distXZ) * Mathf.Min(rimPullSpeed * dt, distXZ);
                moveDelta = new Vector3(step.x, 0.05f * dt, step.z);
            }

            playerMovement.MoveExternal(moveDelta);

            // Subtle rhythmic rope-pull sound
            if (Time.time >= nextPullSoundTime && audioSource != null && ropePullClip != null)
            {
                nextPullSoundTime = Time.time + 0.28f;
                audioSource.pitch = Random.Range(0.92f, 1.10f);
                audioSource.PlayOneShot(ropePullClip, 0.32f);
            }
        }

        private void EvaluateDigZoneState()
        {
            DiggableDirtPatch found = null;
            Vector3 p = transform.position;

            if (cachedPatches != null)
            {
                for (int i = 0; i < cachedPatches.Length; i++)
                {
                    DiggableDirtPatch patch = cachedPatches[i];
                    if (patch == null || !patch.gameObject.activeInHierarchy)
                        continue;

                    Vector3 local = patch.transform.InverseTransformPoint(p);
                    float halfW = patch.Width * 0.5f + 0.65f;
                    float halfL = patch.Length * 0.5f + 0.65f;

                    bool insideXZ = Mathf.Abs(local.x) <= halfW && Mathf.Abs(local.z) <= halfL;
                    bool insideY = local.y >= -2.0f && local.y <= patch.Height + 1.8f;

                    if (insideXZ && insideY)
                    {
                        found = patch;
                        break;
                    }
                }
            }

            if (found == null)
            {
                if (inDigZone)
                {
                    inDigZone = false;
                    canClimbNow = false;
                    activePatch = null;
                    ropeWrapPoints.Clear();
                    if (isClimbing) StopClimbing();
                    SetRopeVisualsActive(false);
                }
                return;
            }

            activePatch = found;
            pitTopY = found.transform.position.y + found.Height;
            EnsureFixedHoistPlaced(found);

            inDigZone = true;

            // Check if there is NO dirt directly under the player's feet AND player is below the pit top
            float feetY = p.y - 1.0f;
            bool belowRim = feetY < pitTopY - 0.35f;
            Vector3 feetPos = new Vector3(p.x, feetY, p.z);
            bool hasDirtUnder = found.IsSolidAtWorldPos(feetPos + Vector3.down * 0.22f) ||
                                found.IsSolidAtWorldPos(feetPos + Vector3.down * 0.55f);

            canClimbNow = belowRim && !hasDirtUnder;
            SetRopeVisualsActive(true);
        }

        /// <summary>
        /// Places the permanent fixed Wooden &amp; Brass Cantilever Hoist at the center of the South Pit
        /// Entrance (facing the open Staging Plaza), overhanging inward over the pit so the rope
        /// never passes through walls or buildings.
        /// </summary>
        private void EnsureFixedHoistPlaced(DiggableDirtPatch patch)
        {
            if (patch == null || (hoistPatch == patch && fixedHoistRoot != null && fixedHoistRoot.activeSelf))
                return;

            hoistPatch = patch;
            float halfL = patch.Length * 0.5f;
            float topLocalY = patch.Height;

            // Base post stands solidly on the open South Staging Plaza outside the curb (-halfL - 0.70f)
            Vector3 localBase = new Vector3(0f, topLocalY, -halfL - 0.70f);
            // Pulley overhangs +0.85m INWARD over the open pit at +2.30m height so rope clears every wall!
            Vector3 localPulley = new Vector3(0f, topLocalY + 2.30f, -halfL + 0.85f);
            Vector3 localDrum = new Vector3(0f, topLocalY + 1.05f, -halfL - 0.55f);
            Vector3 localLanding = new Vector3(0f, topLocalY + 1.05f, -halfL - 1.75f);

            Vector3 baseWorld = patch.transform.TransformPoint(localBase);
            rimAnchorPos = patch.transform.TransformPoint(localPulley);
            winchDrumPos = patch.transform.TransformPoint(localDrum);
            rimLandingPos = patch.transform.TransformPoint(localLanding);

            if (fixedHoistRoot != null)
            {
                fixedHoistRoot.transform.SetPositionAndRotation(baseWorld, patch.transform.rotation);
                fixedHoistRoot.SetActive(true);
            }
        }

        private void RefreshPatchesIfNeeded()
        {
            if (cachedPatches != null && Time.time < nextPatchRefreshTime)
                return;

            nextPatchRefreshTime = Time.time + 2.0f;
            cachedPatches = FindObjectsByType<DiggableDirtPatch>(FindObjectsSortMode.None);

            // Show the fixed hoist permanently as soon as the dig pit is discovered
            if (hoistPatch == null && cachedPatches != null && cachedPatches.Length > 0)
            {
                EnsureFixedHoistPlaced(cachedPatches[0]);
            }
        }

        private void SetRopeVisualsActive(bool active)
        {
            if (waistBeltRoot != null && waistBeltRoot.activeSelf != active)
                waistBeltRoot.SetActive(active);

            if (ropeLine != null && ropeLine.gameObject.activeSelf != active)
                ropeLine.gameObject.SetActive(active);
        }

        private void UpdateRopeVisuals()
        {
            if (!inDigZone)
                return;

            // Keep waist belt visibility synced with 1st-Person (ShadowsOnly) vs F5 3rd-Person (On)
            if (waistBeltRenderers != null && playerMovement != null)
            {
                ShadowCastingMode mode = playerMovement.IsLocalBeanVisible
                    ? ShadowCastingMode.On
                    : ShadowCastingMode.ShadowsOnly;
                for (int i = 0; i < waistBeltRenderers.Length; i++)
                {
                    if (waistBeltRenderers[i] != null && waistBeltRenderers[i].shadowCastingMode != mode)
                        waistBeltRenderers[i].shadowCastingMode = mode;
                }
            }

            if (ropeLine != null)
            {
                Vector3 waistWorld = transform.position + Vector3.down * 0.08f;
                if (playerMovement != null && !playerMovement.IsLocalBeanVisible)
                {
                    // Offset slightly downward in 1st-person so the rope never blocks the crosshair
                    waistWorld += Vector3.down * 0.25f;
                }

                UpdateRopeWrapPoints(waistWorld);

                renderedRopePoints.Clear();
                renderedRopePoints.Add(winchDrumPos);
                renderedRopePoints.Add(rimAnchorPos);

                // Build crisp, taut rope spans: Pulley -> Exact Dirt Contact Bends -> Waist
                Vector3 prev = rimAnchorPos;
                for (int w = 0; w <= ropeWrapPoints.Count; w++)
                {
                    Vector3 next = w < ropeWrapPoints.Count ? ropeWrapPoints[w] : waistWorld;
                    float segDist = Vector3.Distance(prev, next);

                    // Apply subtle catenary droop ONLY on the final open-air span when not climbing and unobstructed
                    bool applySag = (w == ropeWrapPoints.Count) && !isClimbing && segDist > 1.2f;
                    if (applySag)
                    {
                        int subSteps = Mathf.Clamp(Mathf.CeilToInt(segDist / 1.6f), 3, 10);
                        float sag = Mathf.Clamp(segDist * 0.035f, 0.04f, 0.45f);
                        Vector3 midTest = Vector3.Lerp(prev, next, 0.5f) + Vector3.down * sag;
                        if (TryRaycastObstacle(prev, midTest, out _) || TryRaycastObstacle(midTest, next, out _))
                            sag = 0f;

                        for (int s = 1; s <= subSteps; s++)
                        {
                            float t = s / (float)subSteps;
                            Vector3 pt = Vector3.Lerp(prev, next, t);
                            pt.y -= 4f * t * (1f - t) * sag;
                            renderedRopePoints.Add(pt);
                        }
                    }
                    else
                    {
                        renderedRopePoints.Add(next);
                    }

                    prev = next;
                }

                ropeLine.positionCount = renderedRopePoints.Count;
                for (int i = 0; i < renderedRopePoints.Count; i++)
                    ropeLine.SetPosition(i, renderedRopePoints[i]);
            }
        }

        private void UpdateRopeWrapPoints(Vector3 waistWorld)
        {
            float surfaceSkin = ropeWidth * 0.65f + 0.035f;

            // 1. Auto-release any wrap point whose supporting dirt was just dug away
            for (int i = ropeWrapPoints.Count - 1; i >= 0; i--)
            {
                if (!HasNearbyObstacleSurface(ropeWrapPoints[i], 0.24f))
                {
                    ropeWrapPoints.RemoveAt(i);
                }
            }

            // 2. Unwrap any redundant intermediate bend where the direct line (prev -> next) is now completely clear
            for (int i = ropeWrapPoints.Count - 1; i >= 0; i--)
            {
                Vector3 pPrev = i > 0 ? ropeWrapPoints[i - 1] : rimAnchorPos;
                Vector3 pNext = i < ropeWrapPoints.Count - 1 ? ropeWrapPoints[i + 1] : waistWorld;
                if (!TryRaycastObstacle(pPrev, pNext, out _))
                {
                    ropeWrapPoints.RemoveAt(i);
                }
            }

            // 3. Exact Physics.Raycast wrapping: find the exact triangle where the rope meets the dirt patch
            //    (up to 2 corner splits per frame so curved dirt ledges wrap smoothly and immediately)
            for (int iter = 0; iter < 2 && ropeWrapPoints.Count < MaxWrapPoints; iter++)
            {
                Vector3 lastAnchor = ropeWrapPoints.Count > 0
                    ? ropeWrapPoints[ropeWrapPoints.Count - 1]
                    : rimAnchorPos;

                if (!TryRaycastObstacle(lastAnchor, waistWorld, out RaycastHit hitForward))
                    break;

                Vector3 exactContact;
                if (TryRaycastObstacle(waistWorld, lastAnchor, out RaycastHit hitBack) &&
                    (hitForward.point - hitBack.point).sqrMagnitude < 0.75f * 0.75f)
                {
                    // Sharp ledge/corner: average both contact points and offset along their combined outward normal
                    Vector3 avgNormal = (hitForward.normal + hitBack.normal);
                    avgNormal = avgNormal.sqrMagnitude > 0.001f ? avgNormal.normalized : hitForward.normal;
                    exactContact = (hitForward.point + hitBack.point) * 0.5f + avgNormal * surfaceSkin;
                }
                else
                {
                    exactContact = hitForward.point + hitForward.normal * surfaceSkin;
                }

                // Avoid stacking duplicate points on top of each other
                if ((exactContact - lastAnchor).sqrMagnitude < 0.16f * 0.16f ||
                    (exactContact - waistWorld).sqrMagnitude < 0.16f * 0.16f)
                {
                    break;
                }

                ropeWrapPoints.Add(exactContact);
            }
        }

        private bool TryRaycastObstacle(Vector3 from, Vector3 to, out RaycastHit closestHit)
        {
            closestHit = default;
            Vector3 delta = to - from;
            float totalDist = delta.magnitude;
            if (totalDist <= 0.18f)
                return false;

            Vector3 dir = delta / totalDist;
            // Start/end slightly inset (8cm) so we don't re-hit the exact surface a wrap point is already resting on
            const float inset = 0.08f;
            float castDist = totalDist - inset * 2f;
            if (castDist <= 0.04f)
                return false;

            int count = Physics.RaycastNonAlloc(
                from + dir * inset,
                dir,
                raycastBuffer,
                castDist,
                ~0,
                QueryTriggerInteraction.Ignore);

            bool found = false;
            float bestDist = float.MaxValue;
            for (int i = 0; i < count; i++)
            {
                Collider col = raycastBuffer[i].collider;
                if (IsIgnoredRopeCollider(col))
                    continue;

                if (raycastBuffer[i].distance < bestDist)
                {
                    bestDist = raycastBuffer[i].distance;
                    closestHit = raycastBuffer[i];
                    found = true;
                }
            }

            return found;
        }

        private bool HasNearbyObstacleSurface(Vector3 worldPos, float radius)
        {
            int count = Physics.OverlapSphereNonAlloc(worldPos, radius, overlapBuffer, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                if (!IsIgnoredRopeCollider(overlapBuffer[i]))
                    return true;
            }
            return false;
        }

        private bool IsIgnoredRopeCollider(Collider col)
        {
            if (col == null)
                return true;

            Transform ct = col.transform;
            if (ct.IsChildOf(transform))
                return true;

            if (col.GetComponentInParent<CollectibleArtifact>() != null ||
                col.GetComponentInParent<ArtifactDirtPart>() != null ||
                col.GetComponentInParent<TntProjectile>() != null ||
                col.GetComponentInParent<CaveFlareProjectile>() != null)
            {
                return true;
            }

            return false;
        }

        private void UpdatePromptUI(bool gameplayLocked)
        {
            if (promptRoot == null)
                return;

            bool show = gameplayLocked && inDigZone && (canClimbNow || isClimbing);
            if (promptRoot.activeSelf != show)
                promptRoot.SetActive(show);

            if (!show)
                return;

            if (promptText != null)
            {
                promptText.text = isClimbing
                    ? "CLIMBING ROPE TO SURFACE..."
                    : "Hold [C] Climb Rope";
            }

            if (promptBg != null)
            {
                promptBg.color = isClimbing
                    ? new Color(0.45f, 0.31f, 0.08f, 0.92f)
                    : new Color(0.11f, 0.09f, 0.06f, 0.85f);
            }
        }

        private void BuildRopeVisuals()
        {
            Shader litShader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            ropeMat = new Material(litShader);
            Color hempColor = new Color(0.76f, 0.62f, 0.38f, 1f);
            ropeMat.color = hempColor;
            if (ropeMat.HasProperty("_BaseColor")) ropeMat.SetColor("_BaseColor", hempColor);
            if (ropeMat.HasProperty("_Smoothness")) ropeMat.SetFloat("_Smoothness", 0.12f);

            woodMat = new Material(litShader);
            Color timberColor = new Color(0.42f, 0.25f, 0.13f, 1f);
            woodMat.color = timberColor;
            if (woodMat.HasProperty("_BaseColor")) woodMat.SetColor("_BaseColor", timberColor);
            if (woodMat.HasProperty("_Smoothness")) woodMat.SetFloat("_Smoothness", 0.20f);

            brassMat = new Material(litShader);
            Color brassColor = new Color(0.88f, 0.70f, 0.24f, 1f);
            brassMat.color = brassColor;
            if (brassMat.HasProperty("_BaseColor")) brassMat.SetColor("_BaseColor", brassColor);
            if (brassMat.HasProperty("_Metallic")) brassMat.SetFloat("_Metallic", 0.85f);
            if (brassMat.HasProperty("_Smoothness")) brassMat.SetFloat("_Smoothness", 0.75f);

            // 1. Waist Rope Harness wrapped around the bean's waist (under PlayerObj so it turns with the player!)
            Transform beltParent = transform.Find("PlayerObj") ?? transform;
            waistBeltRoot = new GameObject("WaistRopeHarness");
            waistBeltRoot.transform.SetParent(beltParent, false);
            waistBeltRoot.transform.localPosition = new Vector3(0f, -0.06f, 0f);

            // Double-wrapped hemp rope band around the r = 0.50 capsule waist
            CreateNoColliderPrimitive(PrimitiveType.Cylinder, "RopeLoopUpper", waistBeltRoot.transform,
                new Vector3(0f, 0.04f, 0f), Vector3.zero, new Vector3(1.09f, 0.045f, 1.09f), ropeMat);
            CreateNoColliderPrimitive(PrimitiveType.Cylinder, "RopeLoopLower", waistBeltRoot.transform,
                new Vector3(0f, -0.04f, 0f), Vector3.zero, new Vector3(1.08f, 0.045f, 1.08f), ropeMat);
            // Front knot + brass carabiner clasp
            CreateNoColliderPrimitive(PrimitiveType.Sphere, "RopeKnot", waistBeltRoot.transform,
                new Vector3(0f, 0f, 0.53f), Vector3.zero, new Vector3(0.16f, 0.16f, 0.14f), ropeMat);
            CreateNoColliderPrimitive(PrimitiveType.Cube, "BrassCarabiner", waistBeltRoot.transform,
                new Vector3(0f, 0.03f, 0.59f), new Vector3(0f, 0f, 15f), new Vector3(0.08f, 0.14f, 0.06f), brassMat);

            waistBeltRenderers = waistBeltRoot.GetComponentsInChildren<MeshRenderer>(true);

            // 2. Dynamic 3D Catenary Rope LineRenderer
            GameObject lineObj = new GameObject("DigPitSafetyRopeLine");
            ropeLine = lineObj.AddComponent<LineRenderer>();
            ropeLine.useWorldSpace = true;
            ropeLine.startWidth = ropeWidth;
            ropeLine.endWidth = ropeWidth;
            ropeLine.numCapVertices = 4;
            ropeLine.numCornerVertices = 4;
            ropeLine.sharedMaterial = ropeMat;
            ropeLine.shadowCastingMode = ShadowCastingMode.On;
            ropeLine.receiveShadows = true;

            // 3. Fixed Cantilever Wooden & Brass Excavation Hoist at the South Pit Entrance
            fixedHoistRoot = new GameObject("DigPitFixedWinchHoist");
            // Base plinth
            CreateNoColliderPrimitive(PrimitiveType.Cube, "HoistBase", fixedHoistRoot.transform,
                new Vector3(0f, 0.10f, 0f), Vector3.zero, new Vector3(0.75f, 0.20f, 0.75f), woodMat);
            // Main upright timber post
            CreateNoColliderPrimitive(PrimitiveType.Cube, "HoistPost", fixedHoistRoot.transform,
                new Vector3(0f, 1.35f, 0f), Vector3.zero, new Vector3(0.24f, 2.50f, 0.24f), woodMat);
            // Cantilever horizontal boom extending +1.55m forward (+0.85m inward over the open pit!)
            CreateNoColliderPrimitive(PrimitiveType.Cube, "HoistBoom", fixedHoistRoot.transform,
                new Vector3(0f, 2.50f, 0.72f), Vector3.zero, new Vector3(0.20f, 0.20f, 1.85f), woodMat);
            // Angled support brace under boom
            CreateNoColliderPrimitive(PrimitiveType.Cube, "HoistBrace", fixedHoistRoot.transform,
                new Vector3(0f, 2.02f, 0.42f), new Vector3(45f, 0f, 0f), new Vector3(0.14f, 1.15f, 0.14f), woodMat);
            // Winch rope drum mounted on the post
            CreateNoColliderPrimitive(PrimitiveType.Cylinder, "WinchDrum", fixedHoistRoot.transform,
                new Vector3(0f, 1.05f, 0.16f), new Vector3(0f, 0f, 90f), new Vector3(0.28f, 0.24f, 0.28f), ropeMat);
            CreateNoColliderPrimitive(PrimitiveType.Cylinder, "WinchAxle", fixedHoistRoot.transform,
                new Vector3(0f, 1.05f, 0.16f), new Vector3(0f, 0f, 90f), new Vector3(0.08f, 0.36f, 0.08f), brassMat);
            // Overhanging brass pulley wheel hanging at tip of boom (localZ = +1.55m -> +0.85m inside pit!)
            CreateNoColliderPrimitive(PrimitiveType.Cylinder, "PulleyWheel", fixedHoistRoot.transform,
                new Vector3(0f, 2.30f, 1.55f), new Vector3(0f, 0f, 90f), new Vector3(0.26f, 0.08f, 0.26f), brassMat);
            CreateNoColliderPrimitive(PrimitiveType.Cube, "PulleyBracket", fixedHoistRoot.transform,
                new Vector3(0f, 2.40f, 1.55f), Vector3.zero, new Vector3(0.14f, 0.22f, 0.10f), brassMat);

            fixedHoistRoot.SetActive(false);
        }

        private void BuildPromptUI()
        {
            GameObject canvasObj = new GameObject("RopePromptCanvas");
            Canvas c = canvasObj.AddComponent<Canvas>();
            c.renderMode = RenderMode.ScreenSpaceOverlay;
            c.sortingOrder = 60;
            CanvasScaler scaler = canvasObj.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);

            promptRoot = new GameObject("RopePromptPill");
            promptRoot.transform.SetParent(canvasObj.transform, false);
            RectTransform rt = promptRoot.AddComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 0f);
            rt.anchorMax = new Vector2(0.5f, 0f);
            rt.pivot = new Vector2(0.5f, 0f);
            rt.anchoredPosition = new Vector2(0f, 130f);
            rt.sizeDelta = new Vector2(320f, 44f);

            promptBg = promptRoot.AddComponent<Image>();
            promptBg.color = new Color(0.11f, 0.09f, 0.06f, 0.85f);
            Outline ol = promptRoot.AddComponent<Outline>();
            ol.effectColor = new Color(0.86f, 0.67f, 0.28f, 0.9f);
            ol.effectDistance = new Vector2(1.5f, -1.5f);

            GameObject txtObj = new GameObject("PromptText");
            txtObj.transform.SetParent(promptRoot.transform, false);
            promptText = txtObj.AddComponent<Text>();
            Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (font != null) promptText.font = font;
            promptText.text = "Hold [C] Climb Rope";
            promptText.fontSize = 18;
            promptText.fontStyle = FontStyle.Bold;
            promptText.color = new Color(0.98f, 0.88f, 0.56f, 1f);
            promptText.alignment = TextAnchor.MiddleCenter;
            RectTransform tRt = promptText.rectTransform;
            tRt.anchorMin = Vector2.zero;
            tRt.anchorMax = Vector2.one;
            tRt.offsetMin = Vector2.zero;
            tRt.offsetMax = Vector2.zero;

            promptRoot.SetActive(false);
        }

        private void BuildProceduralPullAudio()
        {
            audioSource = gameObject.AddComponent<AudioSource>();
            audioSource.playOnAwake = false;
            audioSource.spatialBlend = 0f;

            const int sampleRate = 44100;
            const float duration = 0.14f;
            int count = Mathf.CeilToInt(sampleRate * duration);
            float[] samples = new float[count];
            System.Random rng = new System.Random(42);
            float lp = 0f;
            for (int i = 0; i < count; i++)
            {
                float t = i / (float)sampleRate;
                float env = Mathf.Sin(Mathf.PI * (t / duration));
                float noise = (float)(rng.NextDouble() * 2.0 - 1.0);
                lp = Mathf.Lerp(lp, noise, 0.12f);
                float creak = Mathf.Sin(2f * Mathf.PI * (160f + t * 280f) * t) * 0.25f;
                samples[i] = (lp * 0.75f + creak) * env * 0.45f;
            }

            ropePullClip = AudioClip.Create("ProceduralRopePull", count, 1, sampleRate, false);
            ropePullClip.SetData(samples, 0);
        }

        private static GameObject CreateNoColliderPrimitive(PrimitiveType type, string name, Transform parent, Vector3 pos, Vector3 euler, Vector3 scale, Material mat)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = Quaternion.Euler(euler);
            go.transform.localScale = scale;

            Collider col = go.GetComponent<Collider>();
            if (col != null) Destroy(col);
            MeshRenderer mr = go.GetComponent<MeshRenderer>();
            if (mr != null && mat != null) mr.sharedMaterial = mat;
            return go;
        }
    }
}
