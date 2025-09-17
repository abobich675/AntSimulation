using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Tilemaps;
using Directions = Hex.Directions;
using PheromoneType = Hex.PheromoneType;
using Enum = System.Enum;
using System.Runtime.InteropServices;

public class SimulationControllerScript : MonoBehaviour
{
    // Adjustables
    public int NUM_ANTS;
    public float SPAWN_DELAY;
    public float TICK_RATE;
    public float CARRYING_CAPACITY;
    public int ANTHILL_SIZE;

    [Space]
    public bool PARALLELISM;

    // Assets
    public GameObject AntPrefab;
    public Tile anthillTile;
    public Tilemap foodMap;
    public Tilemap anthillMap;
    public Tilemap tileMap;
    public ComputeShader hexShader;

    // Data Structures
    private Dictionary<Vector3Int, Hex> hexes = new();
    private List<AntScript> ants = new();
    private List<Hex> anthillHexes = new();

    // GPU References
    ComputeBuffer hexBufferA;
    ComputeBuffer hexBufferB;

    [StructLayout(LayoutKind.Sequential)]
    public struct HexData
    {
        public int neighbors0;
        public int neighbors1;
        public int neighbors2;
        public int neighbors3;
        public int neighbors4;
        public int neighbors5;

        public float pheromoneExploration;
        public float pheromoneForage;
        public float pheromoneFood;
        public float pheromoneHill;

        public float foodValue;
        public int isAnthill;

        public HexData(int[] neighbors, float foodValue = 0, int isAnthill = 0)
        {
            neighbors0 = neighbors[0];
            neighbors1 = neighbors[1];
            neighbors2 = neighbors[2];
            neighbors3 = neighbors[3];
            neighbors4 = neighbors[4];
            neighbors5 = neighbors[5];

            pheromoneExploration = 0;
            pheromoneForage = 0;
            pheromoneFood = 0;
            pheromoneHill = 0;
            
            this.foodValue = foodValue;
            this.isAnthill = isAnthill;
        }
    };

    // Create a Hex object for every filled tile in the tileMap. Store in hexes
    private void BuildGridFromTilemap()
    {
        hexes.Clear();

        // 1. Scan all cells in the tilemap bounds
        BoundsInt bounds = tileMap.cellBounds;

        int arrayIndex = 0;
        for (int x = bounds.xMin; x < bounds.xMax; x++)
        {
            for (int y = bounds.yMin; y < bounds.yMax; y++)
            {
                Vector3Int cellPosition = new Vector3Int(x, y, 0);
                TileBase tile = tileMap.GetTile(cellPosition);

                if (tile != null) // Only add if a tile exists at this position
                {
                    // Check for food
                    TileBase foodTile = foodMap.GetTile(cellPosition);
                    float foodValue = (foodTile != null) ? Hex.MAX_PHEROMONES[Hex.PheromoneType.Food] : 0;

                    // Create Hex
                    Hex hex = new Hex(tileMap, foodMap, cellPosition, arrayIndex, foodValue);
                    hexes[cellPosition] = hex;
                    arrayIndex++;
                }
            }
        }

        // 2. Hook up neighbors
        foreach (var kvp in hexes)
        {
            Vector3Int pos = kvp.Key;
            Hex hex = kvp.Value;

            if (tileMap.cellLayout == GridLayout.CellLayout.Hexagon)
            {
                bool oddRow = (pos.y & 1) != 0;

                Vector3Int[] offsets = oddRow
                    ? new[]
                    {
                        new Vector3Int(1, 1, 0),  // TR
                        new Vector3Int(1, 0, 0),  // R
                        new Vector3Int(1, -1, 0),  // BR
                        new Vector3Int(0, -1, 0), // BL
                        new Vector3Int(-1, 0, 0), // L
                        new Vector3Int(0, 1, 0), // TL
                    }
                    : new[]
                    {
                        new Vector3Int(0, 1, 0),  // TR
                        new Vector3Int(1, 0, 0), // R
                        new Vector3Int(0, -1, 0),  // BR
                        new Vector3Int(-1, -1, 0), // BL
                        new Vector3Int(-1, 0, 0), // L
                        new Vector3Int(-1, 1, 0), // TL
                    };

                Directions[] dirs = (Directions[])System.Enum.GetValues(typeof(Directions));

                for (int i = 0; i < dirs.Length; i++)
                {
                    if (hexes.TryGetValue(pos + offsets[i], out Hex neighbor))
                    {
                        hex.neighbors[dirs[i]] = neighbor;
                    }
                }
            }
        }

        Debug.Log($"Built {hexes.Count} hexes from the tilemap");
    }

    private HexData[] BuildHexArray()
    {
        // Create hexArray
        HexData[] hexArray = new HexData[hexes.Values.Count];
        foreach (Hex hex in hexes.Values)
        {
            hexArray[hex.arrayIndex] = hex.ToHexData();
        }
        return hexArray;
    }

    private void FillGPUMemory()
    {
        // Set Constants
        float[] maxPheromones = new float[4];
        float[] spreadPheromones = new float[4];
        int i = 0;
        foreach (PheromoneType type in Enum.GetValues(typeof(PheromoneType)))
        {
            maxPheromones[i] = Hex.MAX_PHEROMONES[type];
            spreadPheromones[i] = Hex.SPREAD_PHEROMONES[type];
            i++;
        }
        hexShader.SetFloats("MaxPheromones", maxPheromones);
        hexShader.SetFloats("SpreadPheromones", spreadPheromones);

        // Set Hex Array
        HexData[] hexArray = BuildHexArray();
        int stride = Marshal.SizeOf(typeof(HexData));

        hexBufferA = new ComputeBuffer(hexArray.Length, stride);
        hexBufferA.SetData(hexArray);
        hexBufferB = new ComputeBuffer(hexArray.Length, stride);
        hexBufferB.SetData(hexArray);

        int kernel = hexShader.FindKernel("CSMain");
        hexShader.SetBuffer(kernel, "hexes", hexBufferA);
        hexShader.SetBuffer(kernel, "updatedHexes", hexBufferB);
    }

    private void PlaceAnthill()
    {
        Vector3Int[] keys = hexes.Keys.ToArray();
        Hex anthillHex = hexes[keys[Random.Range(0, keys.Length)]];
        anthillHex.isAnthill = true;
        anthillHexes.Add(anthillHex);
        anthillMap.SetTile(anthillHex.cellPos, anthillTile);

        // Expand anthill
        for (int i = 0; i < ANTHILL_SIZE; i++)
        {
            List<Hex> neighborsToAdd = new();
            foreach (Hex hex in anthillHexes)
            {
                foreach (var kvp in hex.neighbors)
                {
                    Hex neighbor = kvp.Value;
                    if (neighbor == null) continue;

                    if (!anthillHexes.Contains(neighbor) && !neighborsToAdd.Contains(neighbor))
                    {
                        neighbor.isAnthill = true;
                        anthillMap.SetTile(hex.cellPos, anthillTile);
                        neighborsToAdd.Add(neighbor);
                    }
                }
            }
            anthillHexes.AddRange(neighborsToAdd.Except(anthillHexes));
        }


    }

    // Spawn ants as spawn location up to global constant NUM_ANTS
    private void SpawnAnts()
    {
        StartCoroutine(SpawnAntsCoroutine());
    }

    private IEnumerator SpawnAntsCoroutine()
    {
        for (int i = 0; i < NUM_ANTS; i++)
        {
            Hex spawnHex = anthillHexes[Random.Range(0, anthillHexes.Count - 1)];
            GameObject newAnt = Instantiate(AntPrefab);
            newAnt.transform.position = spawnHex.GetWorldPos();
            AntScript script = newAnt.GetComponent<AntScript>();
            script.Initialize(hexes, spawnHex);
            script.carrying_capacity = CARRYING_CAPACITY;
            ants.Add(script);

            yield return new WaitForSeconds(SPAWN_DELAY); // waits before next spawn
        }
    }

    // Decrease the amount of pheromone on a given tile by 1
    void PheromoneDecay()
    {
        foreach (var kvp in hexes)
        {
            Hex hex = kvp.Value;
            foreach (Hex.PheromoneType type in System.Enum.GetValues(typeof(Hex.PheromoneType)))
            {
                if (type == Hex.PheromoneType.Food) continue;
                hex.AddPheromone(type, -1);
            }
        }
    }

    // Move to next tick
    private IEnumerator SimulationLoop()
    {
        while (true)
        {
            Tick(); // your update logic
            yield return new WaitForSeconds(1 / TICK_RATE);
        }
    }

    void Tick()
    {
        tickCounter += 1;
        foreach (AntScript ant in ants)
        {
            ant.DoTick();
        }

        if (PARALLELISM)
        {
            int kernel = hexShader.FindKernel("CSMain");

            hexShader.SetBuffer(kernel, "hexes", hexBufferA);
            hexShader.SetBuffer(kernel, "updatedHexes", hexBufferB);

            int threadGroups = Mathf.CeilToInt(hexes.Count / 64f);
            hexShader.Dispatch(kernel, threadGroups, 1, 1);

            var temp = hexBufferA;
            hexBufferA = hexBufferB;
            hexBufferB = hexBufferA;

            HexData[] hexArray = new HexData[hexes.Count];
            hexBufferA.GetData(hexArray);
            
            // Set Hex Pheromone Values
            foreach (Hex hex in hexes.Values)
            {
                HexData hexData = hexArray[hex.arrayIndex];

                hex.SetPheromone(PheromoneType.Exploration, hexData.pheromoneExploration);
                hex.SetPheromone(PheromoneType.Forage, hexData.pheromoneForage);
                hex.SetPheromone(PheromoneType.Food, hexData.pheromoneFood);
                hex.SetPheromone(PheromoneType.Hill, hexData.pheromoneHill);

                hex.HandleColor();
            }
        }
        else
        {
            foreach (Hex hex in hexes.Values)
            {
                hex.DoTick();
            }

            foreach (Hex hex in hexes.Values)
            {
                hex.ApplyTick();
            }
            foreach (Hex hex in hexes.Values)
            {
                hex.HandleColor();
            }
        }

    }

    // Start is called once before the first execution of Update after the MonoBehaviour is created
    void Start()
    {
        lastCheck = Time.time;
        BuildGridFromTilemap();
        PlaceAnthill();
        FillGPUMemory();
        StartCoroutine(SimulationLoop());
        SpawnAnts();
    }

    private int tickCounter = 0;
    private float lastCheck;
    void Update()
    {
        float timeChange = Time.time - lastCheck;
        if (timeChange >= 10)
        {
            float tickRate = tickCounter / timeChange;
            Debug.Log("Tick Rate: " + tickRate);
            lastCheck = Time.time;
            tickCounter = 0;
        }
    }
    
    void OnDestroy() {
        hexBufferA?.Release();
        hexBufferB?.Release();
    }
}
