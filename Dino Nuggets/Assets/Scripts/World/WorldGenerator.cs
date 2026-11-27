using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace DN
{
    public class WorldGenerator : ReplicatedMonoBehaviour
    {
        public static WorldGenerator Instance { get; private set; }

        public struct Chunk
        {
            public string BiomeId;
            public int EntityCount;
            public int MaxEntities;
            public float WaterHeight;
            public float[] WaterCorners;
        }

        [SerializeField] string initialBiomeId;
        [SerializeField] float canvasWidth;
        [SerializeField] int chunks;
        [SerializeField] int density;
        [SerializeField] float depthScale;
        [SerializeField] float heightScale;
        [SerializeField] float noiseWavelength;
        [SerializeField] int noiseOctaves;
        [SerializeField] float noiseMaxPersistence;
        [SerializeField] Transform northOceanPlane;
        [SerializeField] Transform eastOceanPlane;
        [SerializeField] Transform southOceanPlane;
        [SerializeField] Transform westOceanPlane;
        [SerializeField] Transform groundPlane;
        Dictionary<string, Biome> biomeCache = new();
        Dictionary<string, EntitySpawn> entitySpawnCache = new();
        Dictionary<string, (bool OnlyLand, bool OnlyUnderwater, List<EntitySpawn> Entities)> entityPoolCache = new();
        public readonly Dictionary<string, int> SpawnedEntityCounts = new();

        public float CanvasWidth => canvasWidth;
        public int Partitions => chunks;
        public Chunk[,] Chunks { get; private set; }

        protected override void Awake()
        {
            Instance = this;
            transform.position = Vector3.zero;
            northOceanPlane.transform.position = new Vector3(canvasWidth / 2.0f, 0.0f, canvasWidth);
            eastOceanPlane.transform.position = new Vector3(canvasWidth, 0.0f, canvasWidth / 2.0f);
            southOceanPlane.transform.position = new Vector3(canvasWidth / 2.0f, 0.0f, 0.0f);
            westOceanPlane.transform.position = new Vector3(0.0f, 0.0f, canvasWidth / 2.0f);
            groundPlane.transform.position = new Vector3(0.0f, (canvasWidth / chunks) * -depthScale, 0.0f);

            base.Awake();
        }
        void Start()
        {
            if (Network.Instance.IsServer)
                CallRpc(GenerateRpc, UnityEngine.Random.Range(0, int.MaxValue));
        }

        public Vector2Int GetChunk(Vector3 position)
        {
            float chunkSize = canvasWidth / chunks;

            int x = Mathf.FloorToInt(position.x / chunkSize);
            int y = Mathf.FloorToInt(position.z / chunkSize);

            x = Mathf.Clamp(x, 0, chunks - 1);
            y = Mathf.Clamp(y, 0, chunks - 1);

            return new Vector2Int(x, y);
        }
        public Biome GetBiome(string biomeId)
        {
            if (biomeCache.TryGetValue(biomeId, out var value))
                return value;
            Biome biome = new(biomeId);
            biomeCache.Add(biomeId, biome);
            return biome;
        }
        public Biome GetBiome(Vector2Int chunk) => GetBiome(Chunks[chunk.x, chunk.y].BiomeId);
        public Biome GetBiome(Vector3 position) => GetBiome(GetChunk(position));
        public EntitySpawn GetEntitySpawn(string entityId)
        {
            if (entitySpawnCache.TryGetValue(entityId, out var value))
                return value;
            EntitySpawn spawn = new(entityId);
            entitySpawnCache.Add(entityId, spawn);
            return spawn;
        }
        public bool IsUnderwater(Vector3 position)
        {
            float chunkSize = canvasWidth / chunks;

            int x = Mathf.FloorToInt(position.x / chunkSize);
            int y = Mathf.FloorToInt(position.z / chunkSize);

            if (x < 0 || y < 0 || x >= chunks || y >= chunks)
                return position.y < 0.0f;

            float[] corners = Chunks[x, y].WaterCorners;
            if (corners == null)
                return false;

            float u = position.x / chunkSize - x;
            float v = position.z / chunkSize - y;
            float surface = u + v <= 1.0f ?
                corners[0] + u * (corners[1] - corners[0]) + v * (corners[2] - corners[0]) :
                corners[3] + (1.0f - u) * (corners[2] - corners[3]) + (1.0f - v) * (corners[1] - corners[3]);
            return position.y < surface;
        }

        [Rpc]
        public void GenerateRpc(string json)
        {
            int seed = Network.Deserialize<int>(json);
            GameManager.SetSeed(seed);
            Chunks = new Chunk[chunks, chunks];
            GenerateBiomes();
            GenerateTerrainAndWater();
            if (!Network.Instance.IsServer)
                return;
            SpawnEntities();
            SpawnPlayers();
        }
        void GenerateBiomes()
        {
            Stack<(string biomeId, Vector2Int chunk)> remainingChunks = new();
            remainingChunks.Push((initialBiomeId, new Vector2Int(UnityEngine.Random.Range(0, chunks), UnityEngine.Random.Range(0, chunks))));

            while (remainingChunks.Count > 0)
            {
                var _ = remainingChunks.Pop();
                string biomeId = _.biomeId;
                Vector2Int chunk = _.chunk;
                if (!string.IsNullOrEmpty(Chunks[chunk.x, chunk.y].BiomeId))
                    continue;

                Biome biome = GetBiome(biomeId);

                // Claim the chunks within the radius of the biome
                int radius = UnityEngine.Random.Range(biome.MinRadius, biome.MaxRadius + 1);
                int minX = Math.Max(0, chunk.x - radius);
                int maxX = Math.Min(chunks - 1, chunk.x + radius);
                int minY = Math.Max(0, chunk.y - radius);
                int maxY = Math.Min(chunks - 1, chunk.y + radius);
                int radiusSquared = radius * radius;
                for (int x = minX; x <= maxX; ++x)
                {
                    for (int y = minY; y <= maxY; ++y)
                    {
                        int dx = x - chunk.x;
                        int dy = y - chunk.y;
                        if (dx * dx + dy * dy > radiusSquared)
                            continue;

                        if (!string.IsNullOrEmpty(Chunks[x, y].BiomeId))
                            continue;

                        Chunks[x, y].BiomeId = biomeId;
                        Chunks[x, y].EntityCount = 0;
                        Chunks[x, y].MaxEntities = UnityEngine.Random.Range(biome.MinSpawns, biome.MaxSpawns + 1);
                        float depth = (canvasWidth / chunks) * depthScale;
                        Chunks[x, y].WaterHeight = (-depth) + (depth * biome.WaterLevel);
                        Chunks[x, y].WaterCorners = null;
                    }
                }

                // Grab surrounding chunks and enqueue them
                // We use a stack over queue to prevent a circular generation effect
                List<Vector2Int> nextChunks = new();
                ++radius;
                minX = Math.Max(0, chunk.x - radius);
                maxX = Math.Min(chunks - 1, chunk.x + radius);
                minY = Math.Max(0, chunk.y - radius);
                maxY = Math.Min(chunks - 1, chunk.y + radius);
                radiusSquared = radius * radius;
                for (int x = minX; x <= maxX; ++x)
                {
                    for (int y = minY; y <= maxY; ++y)
                    {
                        int dx = x - chunk.x;
                        int dy = y - chunk.y;
                        if (dx * dx + dy * dy > radiusSquared)
                            continue;

                        if (!string.IsNullOrEmpty(Chunks[x, y].BiomeId))
                            continue;

                        nextChunks.Add(new Vector2Int(x, y));
                    }
                }

                // Shuffle and assign the next biome ids
                nextChunks.Shuffle();
                foreach (var nextChunk in nextChunks)
                {
                    string nextBiomeId = null;
                    do
                    {
                        int index = UnityEngine.Random.Range(0, biome.AdjacentBiomes.Length);
                        if (UnityEngine.Random.value <= biome.AdjacentBiomes[index].Probability)
                            nextBiomeId = biome.AdjacentBiomes[index].Id;
                    }
                    while (nextBiomeId == null);
                    remainingChunks.Push((nextBiomeId, nextChunk));
                }
            }
        }
        void GenerateTerrainAndWater()
        {
            float chunkWidth = (canvasWidth / chunks);
            float quadSpacing = chunkWidth / density;
            int vertexWidth = density + 1;
            float2 perlinOffset = new Unity.Mathematics.Random((uint)Mathf.Max(1, UnityEngine.Random.Range(0, int.MaxValue)))
                .NextFloat2(-10000.0f, 10000.0f);

            // Generate terrain mesh
            Vector3[] terrainVertices = new Vector3[vertexWidth * vertexWidth];
            Vector2[] terrainUVs = new Vector2[vertexWidth * vertexWidth];
            int[] terrainTriangles = new int[density * density * 6];
            int t = 0;
            for (int v = 0; v < density; ++v)
            {
                for (int u = 0; u < density; ++u)
                {
                    int a = v * vertexWidth + u;
                    int b = a + 1;
                    int c = a + vertexWidth;
                    int d = c + 1;
                    terrainTriangles[t++] = a; terrainTriangles[t++] = c; terrainTriangles[t++] = b;
                    terrainTriangles[t++] = b; terrainTriangles[t++] = c; terrainTriangles[t++] = d;
                }
            }

            // Generate water mesh
            Vector3[] waterVertices = new Vector3[4];
            Vector2[] waterUVs = new Vector2[4];
            int[] waterTriangles = { 0, 2, 1, 1, 2, 3 };
            float waterFloor = -chunkWidth * depthScale;
            float[,] waterCorners = new float[chunks + 1, chunks + 1];
            for (int cx = 0; cx <= chunks; ++cx)
            {
                for (int cy = 0; cy <= chunks; ++cy)
                {
                    float sum = 0.0f;
                    int count = 0;
                    for (int dx = -1; dx <= 0; ++dx)
                    {
                        for (int dy = -1; dy <= 0; ++dy)
                        {
                            int nx = cx + dx;
                            int ny = cy + dy;
                            if (nx < 0 || ny < 0 || nx >= chunks || ny >= chunks)
                                continue;
                            sum += Chunks[nx, ny].WaterHeight;
                            ++count;
                        }
                    }
                    waterCorners[cx, cy] = sum / count;
                }
            }

            // For each chunk
            for (int x = 0; x < chunks; ++x)
            {
                for (int y = 0; y < chunks; ++y)
                {
                    Biome biome = GetBiome(new Vector2Int(x, y));

                    // For each quad
                    for (int v = 0; v <= density; ++v)
                    {
                        for (int u = 0; u <= density; ++u)
                        {
                            // Calculate terrain height from biome properties and perlin noise
                            float worldX = (x * density + u) * quadSpacing;
                            float worldZ = (y * density + v) * quadSpacing;
                            float height = GetTerrainHeight(biome, worldX, worldZ, chunkWidth, perlinOffset);

                            // Check for chunk borders
                            int minDx = u == 0 ? -1 : 0;
                            int maxDx = u == density ? 1 : 0;
                            int minDy = v == 0 ? -1 : 0;
                            int maxDy = v == density ? 1 : 0;
                            if (minDx != 0 || maxDx != 0 || minDy != 0 || maxDy != 0)
                            {
                                float sum = 0.0f;
                                int count = 0;
                                bool outsideWorld = false;
                                for (int dx = minDx; dx <= maxDx && !outsideWorld; ++dx)
                                {
                                    for (int dy = minDy; dy <= maxDy; ++dy)
                                    {
                                        int cx = x + dx;
                                        int cy = y + dy;
                                        if (cx < 0 || cy < 0 || cx >= chunks || cy >= chunks)
                                        {
                                            outsideWorld = true;
                                            break;
                                        }

                                        // Average if neighboring chunks are new biomes
                                        string otherId = Chunks[cx, cy].BiomeId;
                                        sum += otherId == biome.BiomeId ? height : GetTerrainHeight(GetBiome(otherId), worldX, worldZ, chunkWidth, perlinOffset);
                                        ++count;
                                    }
                                }

                                // Always set the world edge to zero
                                height = outsideWorld ? 0.0f : sum / count;
                            }

                            terrainVertices[v * vertexWidth + u] = new Vector3(u * quadSpacing, height, v * quadSpacing);
                            terrainUVs[v * vertexWidth + u] = new Vector2((float)u / density, (float)v / density);
                        }
                    }

                    // Build each chunk's terrain
                    GameObject gameObject = new($"Terrain [{x}, {y}]");
                    gameObject.transform.position = new Vector3(x * chunkWidth, 0.0f, y * chunkWidth);
                    gameObject.transform.rotation = Quaternion.identity;
                    gameObject.transform.localScale = Vector3.one;
                    gameObject.transform.parent = transform;
                    gameObject.tag = "Terrain";

                    Mesh terrainMesh = new Mesh();
                    terrainMesh.name = gameObject.name;
                    if (vertexWidth * vertexWidth > ushort.MaxValue)
                        terrainMesh.indexFormat = IndexFormat.UInt32;
                    terrainMesh.vertices = terrainVertices;
                    terrainMesh.uv = terrainUVs;
                    terrainMesh.triangles = terrainTriangles;
                    terrainMesh.RecalculateNormals();
                    terrainMesh.RecalculateBounds();

                    gameObject.AddComponent<MeshFilter>().sharedMesh = terrainMesh;
                    gameObject.AddComponent<MeshRenderer>().sharedMaterial = biome.BiomeMaterial.TerrainMaterial;
                    MeshCollider meshCollider = gameObject.AddComponent<MeshCollider>();
                    meshCollider.sharedMesh = terrainMesh;
                    meshCollider.convex = false;

                    if (Chunks[x, y].WaterHeight <= waterFloor)
                        continue;
                    Chunks[x, y].WaterCorners = new float[]
                    {
                        waterCorners[x, y],
                        waterCorners[x + 1, y],
                        waterCorners[x, y + 1],
                        waterCorners[x + 1, y + 1]
                    };

                    // Spawn a plane for the water level
                    waterVertices[0] = new Vector3(0.0f, waterCorners[x, y], 0.0f);
                    waterVertices[1] = new Vector3(chunkWidth, waterCorners[x + 1, y], 0.0f);
                    waterVertices[2] = new Vector3(0.0f, waterCorners[x, y + 1], chunkWidth);
                    waterVertices[3] = new Vector3(chunkWidth, waterCorners[x + 1, y + 1], chunkWidth);
                    waterUVs[0] = new Vector2(x, y);
                    waterUVs[1] = new Vector2(x + 1, y);
                    waterUVs[2] = new Vector2(x, y + 1);
                    waterUVs[3] = new Vector2(x + 1, y + 1);

                    Mesh waterMesh = new Mesh();
                    waterMesh.name = $"Water [{x}, {y}]";
                    waterMesh.vertices = waterVertices;
                    waterMesh.uv = waterUVs;
                    waterMesh.triangles = waterTriangles;
                    waterMesh.RecalculateNormals();
                    waterMesh.RecalculateBounds();

                    gameObject = new GameObject($"Water [{x}, {y}]");
                    gameObject.transform.position = new Vector3(x * chunkWidth, 0.0f, y * chunkWidth);
                    gameObject.transform.rotation = Quaternion.identity;
                    gameObject.transform.localScale = Vector3.one;
                    gameObject.transform.parent = transform;
                    gameObject.tag = "Water";

                    gameObject.AddComponent<MeshFilter>().sharedMesh = waterMesh;
                    gameObject.AddComponent<MeshRenderer>().sharedMaterial = biome.BiomeMaterial.WaterMaterial;
                }
            }

            Physics.SyncTransforms();
        }
        float GetPerlinNoise(float worldX, float worldZ, float persistence, int octaves, float2 perlinOffset)
        {
            float2 position = new float2(worldX, worldZ) / noiseWavelength;

            float height = 0.0f;
            float amplitude = 1.0f;
            float amplitudeSum = 0.0f;
            float frequency = 1.0f;
            for (int o = 0; o < octaves; ++o)
            {
                height += amplitude * noise.cnoise(position * frequency + perlinOffset + o * 100.0f);
                amplitudeSum += amplitude;
                frequency *= 2.0f;
                amplitude *= persistence;
                if (amplitude <= 0.0f)
                    break;
            }

            return Mathf.Clamp(height / amplitudeSum, -1.0f, 1.0f);
        }
        float GetTerrainHeight(Biome biome, float worldX, float worldZ, float chunkWidth, float2 perlinOffset)
        {
            float persistence = (1.0f - Mathf.Clamp01(biome.Smoothness)) * noiseMaxPersistence;
            int octaves = Mathf.Max(1, noiseOctaves);
            float height = GetPerlinNoise(worldX, worldZ, persistence, octaves, perlinOffset);

            if (height > 0.0f)
                return height * biome.MaxHeight * chunkWidth * heightScale;
            return height * biome.MaxDepth * chunkWidth * depthScale;
        }
        void SpawnEntities()
        {
            float chunkWidth = (canvasWidth / chunks);

            // Load all entity spawns into memory
            for (int i = 0; i < GameManager.Instance.EntitiesSpreadsheet.Length; ++i)
                GetEntitySpawn(GameManager.Instance.EntitiesSpreadsheet[i].String("id"));

            // For each chunk
            for (int x = 0; x < chunks; ++x)
            {
                for (int y = 0; y < chunks; ++y)
                {
                    Biome biome = GetBiome(new Vector2Int(x, y));

                    // Cache entity spawns for this biome
                    (bool onlyLand, bool onlyUnderwater, List<EntitySpawn> entities) entityPool;
                    if (!entityPoolCache.TryGetValue(biome.BiomeId, out entityPool))
                    {
                        bool onlyLand = true;
                        bool onlyUnderwater = true;
                        List<EntitySpawn> entities = new();
                        foreach (var entitySpawn in entitySpawnCache.Values)
                        {
                            if (entitySpawn.BiomeIds.Length > 0 && !entitySpawn.BiomeIds.Contains(biome.BiomeId))
                                continue;
                            if (entitySpawn.IgnoredBiomeIds.Length > 0 && entitySpawn.IgnoredBiomeIds.Contains(biome.BiomeId))
                                continue;
                            entities.Add(entitySpawn);
                            if (entitySpawn.Habitat == EntityHabitat.WATER)
                                onlyLand = false;
                            else
                                onlyUnderwater = false;
                        }
                        entityPoolCache.Add(biome.BiomeId, (onlyLand, onlyUnderwater, entities));
                    }
                    if (entityPool.entities.Count == 0)
                        continue;

                    for (int e = 0; e < Chunks[x, y].MaxEntities; ++e)
                    {
                        // Spawn the entity anywhere in the chunk
                        Vector3 ceilingPosition = new Vector3(
                            UnityEngine.Random.Range(chunkWidth * x, chunkWidth * (x + 1)),
                            canvasWidth * heightScale + 1.0f,
                            UnityEngine.Random.Range(chunkWidth * y, chunkWidth * (y + 1))
                        );
                        if (!Physics.Raycast(ceilingPosition, Vector3.down, out var hit) || !hit.collider.gameObject.CompareTag("Terrain"))
                        {
                            --e;
                            continue;
                        }
                        Vector3 spawnPosition = hit.point;

                        // Check if we can spawn any entity here
                        bool underwater = IsUnderwater(spawnPosition);
                        if (entityPool.onlyLand && underwater || entityPool.onlyUnderwater && !underwater)
                        {
                            --e;
                            continue;
                        }

                        // Iterate each entity randomly until we find an entity that can spawn here
                        List<EntitySpawn> pool = new(entityPool.entities);
                        string entityId = null;
                        do
                        {
                            int index = UnityEngine.Random.Range(0, pool.Count);
                            EntitySpawn entitySpawn = pool[index];
                            if (SpawnedEntityCounts.ContainsKey(entitySpawn.EntityId) && SpawnedEntityCounts[entitySpawn.EntityId] + 1 > entitySpawn.MaxSpawns)
                            {
                                pool.RemoveAt(index);
                                continue;
                            }
                            if (underwater && entitySpawn.Habitat != EntityHabitat.WATER)
                            {
                                pool.RemoveAt(index);
                                continue;
                            }
                            if (!underwater && entitySpawn.Habitat == EntityHabitat.WATER)
                            {
                                pool.RemoveAt(index);
                                continue;
                            }
                            if (UnityEngine.Random.value > entitySpawn.SpawnProbability)
                            {
                                pool.RemoveAt(index);
                                continue;
                            }
                            entityId = entitySpawn.EntityId;
                        }
                        while (entityId == null && pool.Count > 0);
                        if (entityId == null)
                            continue;

                        // Spawn and initialize the entity
                        uint netId = Network.Instance.Server.Instantiate(
                            0,
                            "entity",
                            0,
                            spawnPosition,
                            Quaternion.Euler(
                                0.0f,
                                UnityEngine.Random.Range(0.0f, 360.0f),
                                0.0f
                            )
                        );
                        Entity entity = (Entity)Network.Instance.ReplicatedComponents[netId];
                        entity.CallRpc(entity.InitEntityRpc, entityId);
                    }
                }
            }
        }
        void SpawnPlayers()
        {
            // For each player
            foreach (var member in Network.Instance.Lobby.Value.Members)
            {
                ulong clientId = member.Id.Value;

                Vector3 spawnPosition = Vector3.zero;
                do
                {
                    // Spawn the player anywhere, lol
                    Vector3 ceilingPosition = new Vector3(
                        UnityEngine.Random.Range(0.0f, canvasWidth),
                        canvasWidth * heightScale + 1.0f,
                        UnityEngine.Random.Range(0.0f, canvasWidth)
                    );
                    if (!Physics.Raycast(ceilingPosition, Vector3.down, out var hit) || !hit.collider.gameObject.CompareTag("Terrain"))
                        continue;
                    spawnPosition = hit.point;
                }
                // Player needs to be on land
                while (spawnPosition == Vector3.zero || IsUnderwater(spawnPosition));

                // Spawn and initialize the entity
                uint netId = Network.Instance.Server.Instantiate(
                    clientId,
                    "entity",
                    0,
                    spawnPosition,
                    Quaternion.Euler(
                        0.0f,
                        UnityEngine.Random.Range(0.0f, 360.0f),
                        0.0f
                    )
                );
                Entity entity = (Entity)Network.Instance.ReplicatedComponents[netId];
                entity.CallRpc(entity.InitEntityRpc, "player");
            }
        }
        void RespawnEntities()
        {
            float chunkWidth = (canvasWidth / chunks);

            // For each chunk
            for (int x = 0; x < chunks; ++x)
            {
                for (int y = 0; y < chunks; ++y)
                {
                    Biome biome = GetBiome(new Vector2Int(x, y));

                    // Cache entity spawns for this biome
                    (bool onlyLand, bool onlyUnderwater, List<EntitySpawn> entities) entityPool = entityPoolCache[biome.BiomeId];
                    if (entityPool.entities.Count == 0)
                        continue;

                    for (int e = Chunks[x, y].EntityCount; e < Chunks[x, y].MaxEntities; ++e)
                    {
                        // Spawn the entity anywhere in the chunk
                        Vector3 ceilingPosition = new Vector3(
                            UnityEngine.Random.Range(chunkWidth * x, chunkWidth * (x + 1)),
                            canvasWidth * heightScale + 1.0f,
                            UnityEngine.Random.Range(chunkWidth * y, chunkWidth * (y + 1))
                        );
                        if (!Physics.Raycast(ceilingPosition, Vector3.down, out var hit) || !hit.collider.gameObject.CompareTag("Terrain"))
                        {
                            --e;
                            continue;
                        }
                        Vector3 spawnPosition = hit.point;

                        // Check if we can spawn any entity here
                        bool underwater = IsUnderwater(spawnPosition);
                        if (entityPool.onlyLand && underwater || entityPool.onlyUnderwater && !underwater)
                        {
                            --e;
                            continue;
                        }

                        // Iterate each entity randomly until we find an entity that can spawn here
                        List<EntitySpawn> pool = new(entityPool.entities);
                        string entityId = null;
                        do
                        {
                            int index = UnityEngine.Random.Range(0, pool.Count);
                            EntitySpawn entitySpawn = pool[index];
                            if (SpawnedEntityCounts.ContainsKey(entitySpawn.EntityId) && SpawnedEntityCounts[entitySpawn.EntityId] + 1 > entitySpawn.MaxSpawns)
                            {
                                pool.RemoveAt(index);
                                continue;
                            }
                            if (underwater && entitySpawn.Habitat != EntityHabitat.WATER)
                            {
                                pool.RemoveAt(index);
                                continue;
                            }
                            if (!underwater && entitySpawn.Habitat == EntityHabitat.WATER)
                            {
                                pool.RemoveAt(index);
                                continue;
                            }
                            if (UnityEngine.Random.value > entitySpawn.SpawnProbability)
                            {
                                pool.RemoveAt(index);
                                continue;
                            }
                            entityId = entitySpawn.EntityId;
                        }
                        while (entityId == null && pool.Count > 0);
                        if (entityId == null)
                            continue;

                        // Spawn and initialize the entity
                        uint netId = Network.Instance.Server.Instantiate(
                            0,
                            "entity",
                            0,
                            spawnPosition,
                            Quaternion.Euler(
                                0.0f,
                                UnityEngine.Random.Range(0.0f, 360.0f),
                                0.0f
                            )
                        );
                        Entity entity = (Entity)Network.Instance.ReplicatedComponents[netId];
                        entity.CallRpc(entity.InitEntityRpc, entityId);
                    }
                }
            }
        }
    }
}
