using System;
using System.Collections.Generic;
using Unity.Jobs;
using UnityEngine;
using UnityEngine.Events;

namespace Archeology.Mining
{
    /// <summary>
    /// True 3D volumetric diggable dirt mound backed by a density field and Marching Tetrahedra.
    /// Internally partitioned into spatial chunks (default 3x3) so each shovel hit only rebuilds
    /// and recooks the touched chunk's MeshCollider—eliminating digging stutter while keeping
    /// seamless 3D tunneling, dirt chips, audio, and multiplayer sync.
    /// </summary>
    [ExecuteAlways]
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer), typeof(MeshCollider))]
    public class DiggableDirtPatch : MonoBehaviour, IMineable
    {
        public readonly struct CarveOperation
        {
            public readonly Vector3 Point;
            public readonly Vector3 Normal;
            public readonly float Damage;

            public CarveOperation(Vector3 point, Vector3 normal, float damage)
            {
                Point = point;
                Normal = normal;
                Damage = damage;
            }
        }

        private struct BakeMeshJob : IJob
        {
            public EntityId MeshEntityId;
            public void Execute()
            {
                Physics.BakeMesh(MeshEntityId, false, MeshColliderCookingOptions.UseFastMidphase);
            }
        }

        private class DirtChunk
        {
            public int XStart, XEnd;
            public int ZStart, ZEnd;
            public GameObject Obj;
            public MeshFilter Filter;
            public MeshRenderer Renderer;
            public MeshCollider Collider;
            public Mesh Mesh;
            public bool IsDirty;
            public bool IsBakingCollider;
            public JobHandle BakeHandle;
        }

        [Header("Volume Dimensions")]
        [SerializeField, Min(2f)] private float width = 6f;
        [SerializeField, Min(1.5f)] private float height = 3.5f;
        [SerializeField, Min(2f)] private float length = 6f;
        [SerializeField, Range(0.18f, 0.5f)] private float voxelSize = 0.28f;
        [SerializeField, Range(0.1f, 0.9f)] private float isoLevel = 0.5f;
        [SerializeField, Range(1, 4)] private int chunksPerAxis = 3;

        [Header("Digging Behavior")]
        [SerializeField, Min(0)] private int requiredToolTier = 1;
        [SerializeField, Min(0.25f)] private float digRadius = 0.95f;
        [SerializeField, Range(0.1f, 2f)] private float digStrength = 0.85f;
        [SerializeField, Range(0f, 0.5f)] private float carveForwardBias = 0.2f;

        [Header("Dirt Chip Particles")]
        [SerializeField] private Material chipMaterial;
        [SerializeField, Range(4, 40)] private int chipsPerHit = 18;
        [SerializeField, Min(0.02f)] private float chipMinSize = 0.045f;
        [SerializeField, Min(0.02f)] private float chipMaxSize = 0.11f;

        [Header("Audio")]
        [SerializeField] private AudioClip[] digClips;
        [SerializeField, Range(0f, 1f)] private float audioVolume = 0.75f;
        [SerializeField, Range(0.5f, 1.5f)] private float minPitch = 0.88f;
        [SerializeField, Range(0.5f, 1.5f)] private float maxPitch = 1.12f;

        [Header("Events")]
        [SerializeField] private UnityEvent<MiningHitInfo> onDug;

        public float Width => width;
        public float Height => height;
        public float Length => length;
        public float TotalVolume => width * height * length;
        public float DigRadius => digRadius;
        public float DigStrength => digStrength;
        public int RequiredToolTier => requiredToolTier;
        public IReadOnlyList<CarveOperation> CarveHistory => carveHistory;

        public void SetDigStats(float radius, float strength)
        {
            digRadius = Mathf.Clamp(radius, 0.25f, 3.0f);
            digStrength = Mathf.Clamp(strength, 0.1f, 3.0f);
        }
        public event Action<MiningHitInfo> Dug;

        private MeshFilter rootMeshFilter;
        private MeshRenderer rootMeshRenderer;
        private MeshCollider rootMeshCollider;
        private AudioSource audioSource;

        private float[,,] density;
        private float[,,] skyLight;
        private int[] skyBfsQueue;
        private Material runtimeVoxelLitMat;
        private int gridX;
        private int gridY;
        private int gridZ;
        private Vector3 originOffset;

        // Runtime chunked meshes (fast local updates) vs single preview mesh in Edit Mode
        private readonly List<DirtChunk> chunks = new List<DirtChunk>(9);
        private Mesh editPreviewMesh;
        private readonly List<CarveOperation> carveHistory = new List<CarveOperation>(128);

        private readonly List<Vector3> meshVertices = new List<Vector3>(2048);
        private readonly List<Vector3> meshNormals = new List<Vector3>(2048);
        private readonly List<Vector2> meshUvs = new List<Vector2>(2048);
        private readonly List<int> meshTriangles = new List<int>(3072);
        private readonly Queue<DirtChunk> pendingVisualRebuildQueue = new Queue<DirtChunk>(9);

        private ParticleSystem chipParticleSystem;
        private AudioClip proceduralDigClip;

        private static Mesh sharedCubeMesh;

        private void OnEnable()
        {
            CacheComponents();
            InitializeVolume();

            if (Application.isPlaying)
            {
                EnsureAudioSource();
                EnsureChipParticles();
            }
        }

        private void OnValidate()
        {
            width = Mathf.Max(2f, width);
            height = Mathf.Max(1.5f, height);
            length = Mathf.Max(2f, length);
            voxelSize = Mathf.Clamp(voxelSize, 0.18f, 0.5f);
            chunksPerAxis = Mathf.Clamp(chunksPerAxis, 1, 4);
            chipMaxSize = Mathf.Max(chipMinSize, chipMaxSize);
            maxPitch = Mathf.Max(minPitch, maxPitch);

            if (!Application.isPlaying && isActiveAndEnabled)
            {
                CacheComponents();
                InitializeVolume();
            }
        }

        private void Update()
        {
            if (!Application.isPlaying || chunks.Count == 0)
                return;

            // 1. Apply any MeshColliders whose background Physics.BakeMesh job finished
            for (int i = 0; i < chunks.Count; i++)
            {
                DirtChunk c = chunks[i];
                if (c.IsBakingCollider && c.BakeHandle.IsCompleted)
                {
                    c.BakeHandle.Complete();
                    c.IsBakingCollider = false;
                    c.Collider.sharedMesh = null;
                    if (c.Mesh != null && c.Mesh.vertexCount > 0)
                    {
                        c.Collider.sharedMesh = c.Mesh;
                    }
                }
            }

            // 2. Rebuild at most 1 dirty chunk per frame and kick off async off-thread Physics.BakeMesh
            if (pendingVisualRebuildQueue.Count > 0)
            {
                DirtChunk next = pendingVisualRebuildQueue.Dequeue();
                if (next != null && next.IsDirty)
                {
                    if (next.IsBakingCollider)
                    {
                        next.BakeHandle.Complete();
                        next.IsBakingCollider = false;
                    }

                    next.IsDirty = false;
                    RebuildChunkMeshOnly(next);

                    if (next.Mesh.vertexCount > 0)
                    {
                        BakeMeshJob job = new BakeMeshJob { MeshEntityId = next.Mesh.GetEntityId() };
                        next.BakeHandle = job.Schedule();
                        next.IsBakingCollider = true;
                    }
                    else
                    {
                        next.Collider.sharedMesh = null;
                    }
                }
            }
        }

        private void OnDestroy()
        {
            ClearChunks();

            if (editPreviewMesh != null)
            {
                if (Application.isPlaying) Destroy(editPreviewMesh);
                else DestroyImmediate(editPreviewMesh);
            }

            if (proceduralDigClip != null)
            {
                Destroy(proceduralDigClip);
            }
        }

        public bool CanBeMined(int toolTier)
        {
            return toolTier >= requiredToolTier;
        }

        public void Mine(MiningHitInfo hitInfo)
        {
            if (!CanBeMined(hitInfo.ToolTier))
                return;

            bool carved = CarveSphere(hitInfo.HitPoint, hitInfo.HitNormal, hitInfo.Damage, true);
            if (!carved)
                return;

            carveHistory.Add(new CarveOperation(hitInfo.HitPoint, hitInfo.HitNormal, hitInfo.Damage));
            EmitDirtChips(hitInfo.HitPoint, hitInfo.HitNormal);
            PlayDigSound();

            Dug?.Invoke(hitInfo);
            onDug?.Invoke(hitInfo);
        }

        public bool ApplyNetworkCarve(Vector3 worldHitPoint, Vector3 worldHitNormal, float damage, bool playEffects, bool playSound = false)
        {
            bool carved = CarveSphere(worldHitPoint, worldHitNormal, damage, true);
            if (carved)
            {
                carveHistory.Add(new CarveOperation(worldHitPoint, worldHitNormal, damage));
                if (playEffects)
                {
                    EmitDirtChips(worldHitPoint, worldHitNormal);
                }
                if (playSound)
                {
                    PlayDigSound();
                }
            }
            return carved;
        }

        /// <summary>
        /// Blasts a large spherical crater into this dirt volume (used by TNT consumables).
        /// Preserves buried artifacts and immediately wakes their Rigidbody physics.
        /// </summary>
        public bool CarveExplosion(Vector3 worldCenter, float blastRadius, bool playChips = true)
        {
            if (density == null)
                return false;

            float savedRadius = digRadius;
            float savedBias = carveForwardBias;
            float savedStrength = digStrength;

            digRadius = Mathf.Clamp(blastRadius, 1.0f, 8.0f);
            carveForwardBias = 0f;
            digStrength = 2.5f;

            bool carved = CarveSphere(worldCenter, Vector3.up, 60f, true);

            digRadius = savedRadius;
            carveForwardBias = savedBias;
            digStrength = savedStrength;

            if (carved)
            {
                // Record radial blast in history as a strong dig operation so late-joiners & saves preserve it
                carveHistory.Add(new CarveOperation(worldCenter, Vector3.up, blastRadius * 25f));
                if (playChips)
                {
                    EmitDirtChips(worldCenter, Vector3.up);
                }
                WakeExposedArtifactsNear(worldCenter, blastRadius + 2.5f);
            }

            return carved;
        }

        public void ApplyNetworkCarveBatch(Vector3[] points, Vector3[] normals, float[] damages)
        {
            if (points == null || normals == null || damages == null)
                return;

            int count = Mathf.Min(points.Length, Mathf.Min(normals.Length, damages.Length));
            bool anyCarved = false;

            for (int i = 0; i < count; i++)
            {
                if (CarveSphere(points[i], normals[i], damages[i], false))
                {
                    carveHistory.Add(new CarveOperation(points[i], normals[i], damages[i]));
                    anyCarved = true;
                }
            }

            if (anyCarved)
            {
                RebuildAllChunks();
            }
        }

        public void ResetDirt()
        {
            carveHistory.Clear();
            InitializeVolume();
        }

        /// <summary>
        /// Samples a 3x3 column of voxels directly above <paramref name="worldPosition"/> up to the top of the pit,
        /// returning the average thickness of solid dirt in meters (0m = open sky directly above).
        /// </summary>
        public float SampleOverheadDirtThickness(Vector3 worldPosition)
        {
            if (density == null || voxelSize <= 0.0001f)
                return 0f;

            Vector3 localPos = transform.InverseTransformPoint(worldPosition);
            int cx = Mathf.RoundToInt((localPos.x - originOffset.x) / voxelSize);
            int cy = Mathf.RoundToInt((localPos.y - originOffset.y) / voxelSize);
            int cz = Mathf.RoundToInt((localPos.z - originOffset.z) / voxelSize);

            if (cx < 0 || cx >= gridX || cz < 0 || cz >= gridZ)
                return 0f;

            int startY = Mathf.Max(1, cy + 1);
            if (startY >= gridY - 1)
                return 0f;

            int solidCount = 0;
            int columns = 0;

            for (int dz = -1; dz <= 1; dz++)
            {
                int z = cz + dz;
                if (z < 1 || z >= gridZ - 1) continue;

                for (int dx = -1; dx <= 1; dx++)
                {
                    int x = cx + dx;
                    if (x < 1 || x >= gridX - 1) continue;

                    columns++;
                    for (int y = startY; y < gridY - 1; y++)
                    {
                        if (density[x, y, z] >= isoLevel)
                            solidCount++;
                    }
                }
            }

            if (columns == 0)
                return 0f;

            return (solidCount / (float)columns) * voxelSize;
        }

        /// <summary>
        /// Immediately removes all dirt voxels in this volume (used by the Dev Cheat Menu)
        /// so all buried artifacts are exposed at once.
        /// </summary>
        public void ClearAllDirt()
        {
            if (density == null)
                return;

            System.Array.Clear(density, 0, density.Length);
            RecomputeSkyLight();
            pendingVisualRebuildQueue.Clear();
            RebuildAllChunks();
            WakeAllBuriedArtifacts();
        }

        /// <summary>
        /// Returns true if the dirt voxel at <paramref name="worldPos"/> is still solid.
        /// Used by buried artifacts to wake Rigidbody gravity as soon as surrounding dirt is carved away.
        /// </summary>
        public bool IsSolidAtWorldPos(Vector3 worldPos)
        {
            if (density == null)
                return false;

            Vector3 local = transform.InverseTransformPoint(worldPos);
            int gx = Mathf.RoundToInt((local.x - originOffset.x) / voxelSize);
            int gy = Mathf.RoundToInt((local.y - originOffset.y) / voxelSize);
            int gz = Mathf.RoundToInt((local.z - originOffset.z) / voxelSize);

            if (gx < 0 || gx >= gridX || gy < 0 || gy >= gridY || gz < 0 || gz >= gridZ)
                return false;

            return density[gx, gy, gz] >= isoLevel;
        }

        private void WakeExposedArtifactsNear(Vector3 worldCenter, float checkRadius)
        {
            Artifacts.CollectibleArtifact[] artifacts = GetComponentsInChildren<Artifacts.CollectibleArtifact>(false);
            float radSq = checkRadius * checkRadius;
            for (int i = 0; i < artifacts.Length; i++)
            {
                if (artifacts[i] == null || artifacts[i].IsOnCleaningStation)
                    continue;

                if ((artifacts[i].transform.position - worldCenter).sqrMagnitude <= radSq)
                {
                    artifacts[i].EvaluateBuriedSupport(this);
                }
            }
        }

        private void WakeAllBuriedArtifacts()
        {
            Artifacts.CollectibleArtifact[] artifacts = GetComponentsInChildren<Artifacts.CollectibleArtifact>(false);
            for (int i = 0; i < artifacts.Length; i++)
            {
                if (artifacts[i] != null && !artifacts[i].IsOnCleaningStation)
                    artifacts[i].WakePhysics();
            }
        }

        private void CacheComponents()
        {
            if (rootMeshFilter == null) rootMeshFilter = GetComponent<MeshFilter>();
            if (rootMeshRenderer == null) rootMeshRenderer = GetComponent<MeshRenderer>();
            if (rootMeshCollider == null) rootMeshCollider = GetComponent<MeshCollider>();
        }

        private void InitializeVolume()
        {
            if (rootMeshFilter == null || rootMeshCollider == null)
                return;

            // Auto-adapt voxelSize so tall/wide pits (e.g., 100m deep) ALWAYS fill 100% of height
            // flush to the surface instead of truncating below the rim.
            float requiredVoxel = Mathf.Max(width / 90f, Mathf.Max(height / 138f, length / 90f));
            if (voxelSize < requiredVoxel)
                voxelSize = requiredVoxel;

            gridX = Mathf.Clamp(Mathf.CeilToInt(width / voxelSize) + 3, 6, 96);
            gridY = Mathf.Clamp(Mathf.CeilToInt(height / voxelSize) + 3, 6, 144);
            gridZ = Mathf.Clamp(Mathf.CeilToInt(length / voxelSize) + 3, 6, 96);

            density = new float[gridX, gridY, gridZ];
            skyLight = new float[gridX, gridY, gridZ];

            float totalW = (gridX - 1) * voxelSize;
            float totalL = (gridZ - 1) * voxelSize;
            originOffset = new Vector3(-totalW * 0.5f, -voxelSize, -totalL * 0.5f);

            float halfW = width * 0.5f;
            float halfL = length * 0.5f;

            for (int z = 0; z < gridZ; z++)
            {
                for (int y = 0; y < gridY; y++)
                {
                    for (int x = 0; x < gridX; x++)
                    {
                        if (x == 0 || x == gridX - 1 || y == 0 || y == gridY - 1 || z == 0 || z == gridZ - 1)
                        {
                            density[x, y, z] = 0f;
                            continue;
                        }

                        Vector3 pos = GridToLocal(x, y, z);

                        float distX = halfW - Mathf.Abs(pos.x);
                        float distZ = halfL - Mathf.Abs(pos.z);
                        float distTop = height - pos.y;
                        float distBottom = pos.y;

                        float minMargin = Mathf.Min(Mathf.Min(distX, distZ), Mathf.Min(distTop, distBottom));
                        density[x, y, z] = Mathf.Clamp01(0.5f + minMargin / voxelSize);
                    }
                }
            }

            RecomputeSkyLight();

            if (Application.isPlaying)
            {
                // Disable root mesh/collider and use fast spatial child chunks at runtime
                rootMeshFilter.sharedMesh = null;
                rootMeshRenderer.enabled = false;
                rootMeshCollider.enabled = false;
                BuildRuntimeChunks();
            }
            else
            {
                ClearChunks();
                rootMeshRenderer.enabled = true;
                rootMeshCollider.enabled = true;
                if (editPreviewMesh == null)
                    editPreviewMesh = new Mesh { name = "VolumetricDirtPreview" };

                VolumetricMesher.BuildMesh(
                    density, voxelSize, originOffset, isoLevel,
                    meshVertices, meshNormals, meshUvs, meshTriangles, editPreviewMesh, skyLight
                );
                rootMeshFilter.sharedMesh = editPreviewMesh;
                rootMeshCollider.sharedMesh = null;
                rootMeshCollider.sharedMesh = editPreviewMesh;
            }
        }

        private Material GetOrCreateVoxelLitMaterial()
        {
            if (runtimeVoxelLitMat != null)
                return runtimeVoxelLitMat;

            Material src = rootMeshRenderer != null ? rootMeshRenderer.sharedMaterial : null;
            Shader voxelShader = Shader.Find("Archeology/VoxelLitDirt");
            if (voxelShader == null)
                return src;

            runtimeVoxelLitMat = new Material(voxelShader) { name = "VoxelLitDirt_Runtime" };
            if (src != null)
            {
                if (src.HasProperty("_BaseColor"))
                    runtimeVoxelLitMat.SetColor("_BaseColor", src.GetColor("_BaseColor"));
                else if (src.HasProperty("_Color"))
                    runtimeVoxelLitMat.SetColor("_BaseColor", src.GetColor("_Color"));

                if (src.HasProperty("_BaseMap") && src.GetTexture("_BaseMap") != null)
                    runtimeVoxelLitMat.SetTexture("_BaseMap", src.GetTexture("_BaseMap"));
                else if (src.mainTexture != null)
                    runtimeVoxelLitMat.SetTexture("_BaseMap", src.mainTexture);
            }
            return runtimeVoxelLitMat;
        }

        /// <summary>
        /// Propagates world-space 3D voxel sky-light straight down open shafts (1.0) and smoothly around
        /// corners into horizontal tunnels via 3D BFS flood-fill (Minecraft-style sky-light propagation).
        /// </summary>
        private void RecomputeSkyLight()
        {
            if (density == null)
                return;

            if (skyLight == null || skyLight.GetLength(0) != gridX || skyLight.GetLength(1) != gridY || skyLight.GetLength(2) != gridZ)
                skyLight = new float[gridX, gridY, gridZ];
            else
                System.Array.Clear(skyLight, 0, skyLight.Length);

            int totalCells = gridX * gridY * gridZ;
            if (skyBfsQueue == null || skyBfsQueue.Length < totalCells)
                skyBfsQueue = new int[totalCells];

            int qHead = 0;
            int qTail = 0;
            int strideZ = gridX * gridY;

            // 1. Seed vertical sky columns strictly inside the pit interior (never down the outer retaining wall shell)
            for (int z = 1; z < gridZ - 1; z++)
            {
                for (int x = 1; x < gridX - 1; x++)
                {
                    for (int y = gridY - 1; y >= 1; y--)
                    {
                        if (density[x, y, z] >= isoLevel)
                            break;

                        skyLight[x, y, z] = 1.0f;

                        // Enqueue air cells that can spill sideways into covered tunnels
                        bool canSpill =
                            (x > 1 && density[x - 1, y, z] < isoLevel) ||
                            (x < gridX - 2 && density[x + 1, y, z] < isoLevel) ||
                            (z > 1 && density[x, y, z - 1] < isoLevel) ||
                            (z < gridZ - 2 && density[x, y, z + 1] < isoLevel);

                        if (canSpill && qTail < skyBfsQueue.Length)
                        {
                            skyBfsQueue[qTail++] = x + y * gridX + z * strideZ;
                        }
                    }
                }
            }

            // 2. 3D BFS flood-fill around tunnel corners (~14 voxels / ~10m of smooth sky-light spill into horizontal tunnels)
            const float stepDecay = 1f / 14.0f;
            while (qHead < qTail)
            {
                int packed = skyBfsQueue[qHead++];
                int z = packed / strideZ;
                int rem = packed - z * strideZ;
                int y = rem / gridX;
                int x = rem - y * gridX;

                float nextVal = skyLight[x, y, z] - stepDecay;
                if (nextVal <= 0.01f)
                    continue;

                // 6-neighbor propagation inside pit interior air voxels
                if (x > 1 && density[x - 1, y, z] < isoLevel && nextVal > skyLight[x - 1, y, z])
                {
                    skyLight[x - 1, y, z] = nextVal;
                    if (qTail < skyBfsQueue.Length) skyBfsQueue[qTail++] = (x - 1) + y * gridX + z * strideZ;
                }
                if (x < gridX - 2 && density[x + 1, y, z] < isoLevel && nextVal > skyLight[x + 1, y, z])
                {
                    skyLight[x + 1, y, z] = nextVal;
                    if (qTail < skyBfsQueue.Length) skyBfsQueue[qTail++] = (x + 1) + y * gridX + z * strideZ;
                }
                if (z > 1 && density[x, y, z - 1] < isoLevel && nextVal > skyLight[x, y, z - 1])
                {
                    skyLight[x, y, z - 1] = nextVal;
                    if (qTail < skyBfsQueue.Length) skyBfsQueue[qTail++] = x + y * gridX + (z - 1) * strideZ;
                }
                if (z < gridZ - 2 && density[x, y, z + 1] < isoLevel && nextVal > skyLight[x, y, z + 1])
                {
                    skyLight[x, y, z + 1] = nextVal;
                    if (qTail < skyBfsQueue.Length) skyBfsQueue[qTail++] = x + y * gridX + (z + 1) * strideZ;
                }
                if (y > 1 && density[x, y - 1, z] < isoLevel && nextVal > skyLight[x, y - 1, z])
                {
                    skyLight[x, y - 1, z] = nextVal;
                    if (qTail < skyBfsQueue.Length) skyBfsQueue[qTail++] = x + (y - 1) * gridX + z * strideZ;
                }
                if (y < gridY - 1 && density[x, y + 1, z] < isoLevel && nextVal > skyLight[x, y + 1, z])
                {
                    skyLight[x, y + 1, z] = nextVal;
                    if (qTail < skyBfsQueue.Length) skyBfsQueue[qTail++] = x + (y + 1) * gridX + z * strideZ;
                }
            }
        }

        private void BuildRuntimeChunks()
        {
            ClearChunks();

            int cellsX = gridX - 1;
            int cellsZ = gridZ - 1;
            int countX = Mathf.Max(1, chunksPerAxis);
            int countZ = Mathf.Max(1, chunksPerAxis);

            Material mat = GetOrCreateVoxelLitMaterial();

            for (int cz = 0; cz < countZ; cz++)
            {
                int zStart = (cz * cellsZ) / countZ;
                int zEnd = ((cz + 1) * cellsZ) / countZ;

                for (int cx = 0; cx < countX; cx++)
                {
                    int xStart = (cx * cellsX) / countX;
                    int xEnd = ((cx + 1) * cellsX) / countX;

                    GameObject chunkObj = new GameObject($"DirtChunk_{cx}_{cz}");
                    chunkObj.layer = gameObject.layer; // Preserve Layer 6 (Ground) so jumping works everywhere!
                    chunkObj.transform.SetParent(transform, false);
                    chunkObj.transform.localPosition = Vector3.zero;
                    chunkObj.transform.localRotation = Quaternion.identity;
                    chunkObj.transform.localScale = Vector3.one;

                    MeshFilter mf = chunkObj.AddComponent<MeshFilter>();
                    MeshRenderer mr = chunkObj.AddComponent<MeshRenderer>();
                    mr.sharedMaterial = mat;

                    MeshCollider mc = chunkObj.AddComponent<MeshCollider>();
                    // Fast midphase cooking avoids expensive mesh cleaning/welding spikes on main thread
                    mc.cookingOptions = MeshColliderCookingOptions.UseFastMidphase;

                    Mesh chunkMesh = new Mesh { name = $"DirtChunkMesh_{cx}_{cz}" };
                    chunkMesh.MarkDynamic();

                    DirtChunk chunk = new DirtChunk
                    {
                        XStart = xStart,
                        XEnd = xEnd,
                        ZStart = zStart,
                        ZEnd = zEnd,
                        Obj = chunkObj,
                        Filter = mf,
                        Renderer = mr,
                        Collider = mc,
                        Mesh = chunkMesh
                    };

                    RebuildChunk(chunk);
                    chunks.Add(chunk);
                }
            }
        }

        private void ClearChunks()
        {
            pendingVisualRebuildQueue.Clear();
            for (int i = 0; i < chunks.Count; i++)
            {
                if (chunks[i].IsBakingCollider)
                {
                    chunks[i].BakeHandle.Complete();
                    chunks[i].IsBakingCollider = false;
                }

                if (chunks[i].Mesh != null)
                {
                    if (Application.isPlaying) Destroy(chunks[i].Mesh);
                    else DestroyImmediate(chunks[i].Mesh);
                }

                if (chunks[i].Obj != null)
                {
                    if (Application.isPlaying) Destroy(chunks[i].Obj);
                    else DestroyImmediate(chunks[i].Obj);
                }
            }
            chunks.Clear();
        }

        private bool CarveSphere(Vector3 worldHitPoint, Vector3 worldHitNormal, float damage, bool rebuildAffectedChunks)
        {
            if (density == null)
                return false;

            Vector3 localHit = transform.InverseTransformPoint(worldHitPoint);
            Vector3 localNormal = worldHitNormal.sqrMagnitude > 0.001f
                ? transform.InverseTransformDirection(worldHitNormal).normalized
                : Vector3.up;

            Vector3 carveCenter = localHit - localNormal * (digRadius * carveForwardBias);

            float powerScale = Mathf.Clamp(damage / 25f, 0.5f, 2.5f);
            float effectiveStrength = digStrength * powerScale;
            float radiusSq = digRadius * digRadius;

            int minX = Mathf.Max(1, Mathf.FloorToInt((carveCenter.x - digRadius - originOffset.x) / voxelSize));
            int maxX = Mathf.Min(gridX - 2, Mathf.CeilToInt((carveCenter.x + digRadius - originOffset.x) / voxelSize));
            int minY = Mathf.Max(1, Mathf.FloorToInt((carveCenter.y - digRadius - originOffset.y) / voxelSize));
            int maxY = Mathf.Min(gridY - 2, Mathf.CeilToInt((carveCenter.y + digRadius - originOffset.y) / voxelSize));
            int minZ = Mathf.Max(1, Mathf.FloorToInt((carveCenter.z - digRadius - originOffset.z) / voxelSize));
            int maxZ = Mathf.Min(gridZ - 2, Mathf.CeilToInt((carveCenter.z + digRadius - originOffset.z) / voxelSize));

            bool modified = false;

            for (int z = minZ; z <= maxZ; z++)
            {
                for (int y = minY; y <= maxY; y++)
                {
                    for (int x = minX; x <= maxX; x++)
                    {
                        float current = density[x, y, z];
                        if (current <= 0f)
                            continue;

                        Vector3 voxelPos = GridToLocal(x, y, z);
                        float distSq = (voxelPos - carveCenter).sqrMagnitude;
                        if (distSq >= radiusSq)
                            continue;

                        float t = Mathf.Sqrt(distSq) / digRadius;
                        float falloff = 1f - t * t * (3f - 2f * t);
                        float next = Mathf.Max(0f, current - effectiveStrength * falloff);

                        if (next < current)
                        {
                            density[x, y, z] = next;
                            modified = true;
                        }
                    }
                }
            }

            if (!modified)
                return false;

            // Automatically destroy any small disconnected floating dirt crumbs left around the carve!
            PruneSmallFloatingIslands(ref minX, ref maxX, ref minY, ref maxY, ref minZ, ref maxZ);

            // Recompute world-space 3D voxel sky-light so shafts & tunnels update lighting live
            RecomputeSkyLight();

            if (rebuildAffectedChunks)
            {
                // Expand by light spill margin so adjacent tunnel chunks receive newly spilled skylight
                const int lightMargin = 15;
                RebuildChunksInRange(minX - lightMargin, maxX + lightMargin, minZ - lightMargin, maxZ + lightMargin);
            }

            // Wake physics on any buried artifacts that just lost their dirt support
            WakeExposedArtifactsNear(worldHitPoint, digRadius + 2.2f);
            return true;
        }

        private static readonly Vector3Int[] NeighborOffsets6 =
        {
            new Vector3Int(1, 0, 0), new Vector3Int(-1, 0, 0),
            new Vector3Int(0, 1, 0), new Vector3Int(0, -1, 0),
            new Vector3Int(0, 0, 1), new Vector3Int(0, 0, -1)
        };

        /// <summary>
        /// Runs a fast bounded 3D BFS around the carved region and removes any tiny isolated
        /// solid voxel cluster (&lt;= 14 voxels) floating in mid-air.
        /// </summary>
        private void PruneSmallFloatingIslands(ref int dirtyMinX, ref int dirtyMaxX, ref int dirtyMinY, ref int dirtyMaxY, ref int dirtyMinZ, ref int dirtyMaxZ)
        {
            const int pad = 4;
            const int maxFloatingIslandVoxels = 14;

            int bx0 = Mathf.Max(1, dirtyMinX - pad);
            int bx1 = Mathf.Min(gridX - 2, dirtyMaxX + pad);
            int by0 = Mathf.Max(1, dirtyMinY - pad);
            int by1 = Mathf.Min(gridY - 2, dirtyMaxY + pad);
            int bz0 = Mathf.Max(1, dirtyMinZ - pad);
            int bz1 = Mathf.Min(gridZ - 2, dirtyMaxZ + pad);

            int sx = bx1 - bx0 + 1;
            int sy = by1 - by0 + 1;
            int sz = bz1 - bz0 + 1;
            if (sx <= 0 || sy <= 0 || sz <= 0)
                return;

            bool[,,] visited = new bool[sx, sy, sz];
            Queue<Vector3Int> queue = new Queue<Vector3Int>(32);
            List<Vector3Int> component = new List<Vector3Int>(maxFloatingIslandVoxels + 2);

            for (int z = bz0; z <= bz1; z++)
            {
                for (int y = by0; y <= by1; y++)
                {
                    for (int x = bx0; x <= bx1; x++)
                    {
                        if (visited[x - bx0, y - by0, z - bz0] || density[x, y, z] < isoLevel)
                            continue;

                        visited[x - bx0, y - by0, z - bz0] = true;
                        queue.Clear();
                        component.Clear();
                        queue.Enqueue(new Vector3Int(x, y, z));

                        bool anchored = false;

                        while (queue.Count > 0)
                        {
                            Vector3Int cur = queue.Dequeue();
                            component.Add(cur);

                            // If it touches the pit floor, outer walls, or search-box border, it is anchored to the main mass
                            if (cur.y <= 1 || cur.x <= 1 || cur.x >= gridX - 2 || cur.z <= 1 || cur.z >= gridZ - 2 ||
                                cur.x == bx0 || cur.x == bx1 || cur.y == by0 || cur.y == by1 || cur.z == bz0 || cur.z == bz1)
                            {
                                anchored = true;
                            }

                            if (component.Count > maxFloatingIslandVoxels)
                            {
                                anchored = true;
                            }

                            for (int n = 0; n < 6; n++)
                            {
                                Vector3Int next = cur + NeighborOffsets6[n];
                                if (next.x < bx0 || next.x > bx1 || next.y < by0 || next.y > by1 || next.z < bz0 || next.z > bz1)
                                    continue;

                                if (visited[next.x - bx0, next.y - by0, next.z - bz0])
                                    continue;

                                if (density[next.x, next.y, next.z] < isoLevel)
                                    continue;

                                visited[next.x - bx0, next.y - by0, next.z - bz0] = true;
                                queue.Enqueue(next);
                            }
                        }

                        if (!anchored && component.Count <= maxFloatingIslandVoxels)
                        {
                            for (int i = 0; i < component.Count; i++)
                            {
                                Vector3Int v = component[i];
                                density[v.x, v.y, v.z] = 0f;
                                if (v.x < dirtyMinX) dirtyMinX = v.x;
                                if (v.x > dirtyMaxX) dirtyMaxX = v.x;
                                if (v.y < dirtyMinY) dirtyMinY = v.y;
                                if (v.y > dirtyMaxY) dirtyMaxY = v.y;
                                if (v.z < dirtyMinZ) dirtyMinZ = v.z;
                                if (v.z > dirtyMaxZ) dirtyMaxZ = v.z;
                            }
                        }
                    }
                }
            }
        }

        private void RebuildChunksInRange(int cellMinX, int cellMaxX, int cellMinZ, int cellMaxZ)
        {
            if (chunks.Count == 0)
            {
                BuildRuntimeChunks();
                return;
            }

            // Enqueue affected chunks so Update() rebuilds 1/frame and bakes PhysX off the main thread
            for (int i = 0; i < chunks.Count; i++)
            {
                DirtChunk c = chunks[i];
                if (c.XEnd <= cellMinX || c.XStart > cellMaxX || c.ZEnd <= cellMinZ || c.ZStart > cellMaxZ)
                    continue;

                if (!c.IsDirty)
                {
                    c.IsDirty = true;
                    pendingVisualRebuildQueue.Enqueue(c);
                }
            }
        }

        private void RebuildAllChunks()
        {
            if (chunks.Count == 0)
            {
                BuildRuntimeChunks();
                return;
            }

            for (int i = 0; i < chunks.Count; i++)
            {
                if (!chunks[i].IsDirty)
                {
                    chunks[i].IsDirty = true;
                    pendingVisualRebuildQueue.Enqueue(chunks[i]);
                }
            }
        }

        private void RebuildChunkMeshOnly(DirtChunk chunk)
        {
            VolumetricMesher.BuildMeshRange(
                density,
                chunk.XStart, chunk.XEnd,
                0, gridY - 1,
                chunk.ZStart, chunk.ZEnd,
                voxelSize,
                originOffset,
                isoLevel,
                meshVertices,
                meshNormals,
                meshUvs,
                meshTriangles,
                chunk.Mesh,
                skyLight
            );

            chunk.Filter.sharedMesh = chunk.Mesh;
        }

        private void RebuildChunk(DirtChunk chunk)
        {
            RebuildChunkMeshOnly(chunk);
            chunk.Collider.sharedMesh = null;
            if (chunk.Mesh.vertexCount > 0)
            {
                chunk.Collider.sharedMesh = chunk.Mesh;
            }
        }

        private Vector3 GridToLocal(int x, int y, int z)
        {
            return new Vector3(
                x * voxelSize + originOffset.x,
                y * voxelSize + originOffset.y,
                z * voxelSize + originOffset.z
            );
        }

        private void EmitDirtChips(Vector3 worldHitPoint, Vector3 worldHitNormal)
        {
            if (!Application.isPlaying)
                return;

            EnsureChipParticles();
            if (chipParticleSystem == null)
                return;

            Transform psTransform = chipParticleSystem.transform;
            Vector3 upDir = worldHitNormal.sqrMagnitude > 0.001f ? worldHitNormal.normalized : Vector3.up;
            psTransform.position = worldHitPoint + upDir * 0.04f;
            psTransform.rotation = Quaternion.LookRotation(upDir);

            chipParticleSystem.Emit(chipsPerHit);
        }

        private void EnsureChipParticles()
        {
            if (chipParticleSystem != null)
                return;

            GameObject psObj = new GameObject("DirtChipParticles");
            psObj.transform.SetParent(transform, false);
            chipParticleSystem = psObj.AddComponent<ParticleSystem>();

            ParticleSystem.MainModule main = chipParticleSystem.main;
            main.playOnAwake = false;
            main.loop = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.35f, 0.7f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(1.6f, 4.0f);
            main.startSize = new ParticleSystem.MinMaxCurve(chipMinSize, chipMaxSize);
            main.startRotation3D = true;
            main.startRotationX = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startRotationY = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startRotationZ = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.gravityModifier = 1.6f;
            main.maxParticles = 128;

            ParticleSystem.EmissionModule emission = chipParticleSystem.emission;
            emission.enabled = false;

            ParticleSystem.ShapeModule shape = chipParticleSystem.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 38f;
            shape.radius = 0.14f;

            ParticleSystem.RotationOverLifetimeModule rot = chipParticleSystem.rotationOverLifetime;
            rot.enabled = true;
            rot.separateAxes = true;
            rot.x = new ParticleSystem.MinMaxCurve(-6f, 6f);
            rot.y = new ParticleSystem.MinMaxCurve(-6f, 6f);
            rot.z = new ParticleSystem.MinMaxCurve(-6f, 6f);

            ParticleSystem.SizeOverLifetimeModule sizeOverLife = chipParticleSystem.sizeOverLifetime;
            sizeOverLife.enabled = true;
            AnimationCurve shrinkCurve = new AnimationCurve(
                new Keyframe(0f, 1f),
                new Keyframe(0.75f, 0.85f),
                new Keyframe(1f, 0f)
            );
            sizeOverLife.size = new ParticleSystem.MinMaxCurve(1f, shrinkCurve);

            ParticleSystemRenderer psRenderer = psObj.GetComponent<ParticleSystemRenderer>();
            psRenderer.renderMode = ParticleSystemRenderMode.Mesh;
            psRenderer.mesh = GetSharedCubeMesh();
            psRenderer.sharedMaterial = chipMaterial != null
                ? chipMaterial
                : (rootMeshRenderer != null ? rootMeshRenderer.sharedMaterial : null);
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
            audioSource.spatialBlend = 0.85f;
            audioSource.minDistance = 1.5f;
            audioSource.maxDistance = 16f;
        }

        private void PlayDigSound()
        {
            if (!Application.isPlaying)
                return;

            EnsureAudioSource();

            AudioClip clipToPlay = null;
            if (digClips != null && digClips.Length > 0)
            {
                clipToPlay = digClips[UnityEngine.Random.Range(0, digClips.Length)];
            }

            if (clipToPlay == null)
            {
                if (proceduralDigClip == null)
                {
                    proceduralDigClip = CreateProceduralDirtClip();
                }
                clipToPlay = proceduralDigClip;
            }

            audioSource.pitch = UnityEngine.Random.Range(minPitch, maxPitch);
            audioSource.PlayOneShot(clipToPlay, audioVolume);
        }

        private static AudioClip CreateProceduralDirtClip()
        {
            const int sampleRate = 44100;
            const float duration = 0.22f;
            int sampleCount = Mathf.CeilToInt(sampleRate * duration);
            float[] samples = new float[sampleCount];

            System.Random rng = new System.Random(42);
            float lowPass = 0f;
            float gritPass = 0f;

            for (int i = 0; i < sampleCount; i++)
            {
                float t = (float)i / sampleCount;
                float white = (float)(rng.NextDouble() * 2.0 - 1.0);

                float thudEnv = Mathf.Exp(-t * 24f);
                float thud = Mathf.Sin(2f * Mathf.PI * Mathf.Lerp(135f, 52f, t) * (i / (float)sampleRate)) * thudEnv * 0.65f;

                lowPass = Mathf.Lerp(lowPass, white, 0.14f);
                gritPass = Mathf.Lerp(gritPass, white, 0.45f) - lowPass * 0.5f;
                float crunchEnv = Mathf.Sin(Mathf.Min(1f, t * 5f) * Mathf.PI * 0.5f) * Mathf.Exp(-t * 10f);
                float crunch = (lowPass * 0.55f + gritPass * 0.45f) * crunchEnv * 0.9f;

                samples[i] = Mathf.Clamp(thud + crunch, -1f, 1f);
            }

            AudioClip clip = AudioClip.Create("ProceduralDirtDig", sampleCount, 1, sampleRate, false);
            clip.SetData(samples, 0);
            return clip;
        }

        private static Mesh GetSharedCubeMesh()
        {
            if (sharedCubeMesh == null)
            {
                GameObject temp = GameObject.CreatePrimitive(PrimitiveType.Cube);
                sharedCubeMesh = temp.GetComponent<MeshFilter>().sharedMesh;
                if (Application.isPlaying)
                    Destroy(temp);
                else
                    DestroyImmediate(temp);
            }
            return sharedCubeMesh;
        }
    }
}
