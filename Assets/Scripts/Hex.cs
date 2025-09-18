using System;
using System.Collections.Generic;
using Unity.VisualScripting;
using UnityEngine;
using UnityEngine.Tilemaps;
using HexData = SimulationControllerScript.HexData;

public class Hex
{

    // ------------------------------------
    // Enums & Dictionaries
    // ------------------------------------
    public enum Directions
    {
        Top_Right,
        Right,
        Bottom_Right,
        Bottom_Left,
        Left,
        Top_Left
    }

    public enum PheromoneType
    {
        Exploration,
        Forage,
        Food,
        Hill,
    }

    static public Dictionary<PheromoneType, float> MAX_PHEROMONES = new Dictionary<PheromoneType, float>
    {
        { PheromoneType.Exploration, 2000 },
        { PheromoneType.Forage, 1000 },
        { PheromoneType.Food, 10000 },
        { PheromoneType.Hill, 100000 },
    };

    static public Dictionary<PheromoneType, float> SPREAD_PHEROMONES = new Dictionary<PheromoneType, float>
    {
        { PheromoneType.Exploration, 0.001f },
        { PheromoneType.Forage, 0.001f },
        { PheromoneType.Food, 0.1f },
        { PheromoneType.Hill, 0.15f },
    };

    // ------------------------------------
    // Variables
    // ------------------------------------
    public Dictionary<Directions, Hex> neighbors = new();
    public Vector3Int cellPos;
    public int arrayIndex;
    public Tilemap tileMap;
    public Tilemap foodMap;

    public Dictionary<PheromoneType, float> pheromones = new();
    private float foodValue;
    public bool isAnthill;

    private Dictionary<PheromoneType, float> changes = new();

    // ------------------------------------
    // Constructor
    // ------------------------------------
    public Hex(Tilemap tileMap, Tilemap foodMap, Vector3Int cellPos, int arrayIndex, float foodValue)
    {
        this.tileMap = tileMap;
        this.foodMap = foodMap;
        this.cellPos = cellPos;
        this.arrayIndex = arrayIndex;
        this.foodValue = foodValue;

        // Initialize all pheromone types with 0
        foreach (PheromoneType type in Enum.GetValues(typeof(PheromoneType)))
        {
            pheromones[type] = 0;
            changes[type] = 0;
        }

        // Initialize neighbors to null
        Directions[] dirs = (Directions[])Enum.GetValues(typeof(Directions));
        for (int i = 0; i < dirs.Length; i++)
        {
            neighbors[dirs[i]] = null;
        }
    }

    // ------------------------------------
    // Methods
    // ------------------------------------

    public HexData ToHexData()
    {
        int[] neighborArray = new int[6];
        int i = 0;
        foreach (Hex neighbor in neighbors.Values)
        {
            if (neighbor == null)
            {
                neighborArray[i] = -1;
            }
            else
            {
                neighborArray[i] = neighbor.arrayIndex;
            }
            i++;
        }

        HexData hexData = new HexData(neighborArray, foodValue, isAnthill ? 1 : 0);
        hexData.pheromoneExploration = pheromones[PheromoneType.Exploration];
        hexData.pheromoneForage = pheromones[PheromoneType.Forage];
        hexData.pheromoneFood = pheromones[PheromoneType.Food];
        hexData.pheromoneHill = pheromones[PheromoneType.Hill];

        return hexData;
    }

    public Vector3 GetWorldPos()
    {
        return tileMap.CellToWorld(cellPos);
    }

    // Pheromones
    public float GetPheromone(PheromoneType type)
    {
        return pheromones[type];
    }

    private void PheromoneDecay()
    {
        foreach (PheromoneType type in Enum.GetValues(typeof(PheromoneType)))
        {
            if (type == PheromoneType.Food || type == PheromoneType.Hill) continue;
            // AddPheromone(type, -1);
        }
    }

    private void SpreadPheromones()
    {

        foreach (PheromoneType type in Enum.GetValues(typeof(PheromoneType)))
        {
            float spread = pheromones[type] * SPREAD_PHEROMONES[type];

            foreach (var kvp in neighbors)
            {
                Hex hex = kvp.Value;
                if (hex == null)
                {
                    // AddPheromone(type, -spread); // Vent pheromones when reaching an edge. Potentially Temporary
                    continue;
                }

                float neighbor_spread = hex.GetPheromone(type) * SPREAD_PHEROMONES[type];
                // AddPheromone(type, neighbor_spread - spread);
            }
        }
    }

    // Food
    public float GetFood()
    {
        return foodValue;
    }

    public void SetFood(float value)
    {
        foodValue = value;
        if (foodValue <= 0) foodMap.SetTile(cellPos, null);
    }

    public void AddFood(float amount)
    {
        foodValue += amount;
        if (foodValue <= 0) foodMap.SetTile(cellPos, null);
    }

    public void HandleColor()
    {
        float red = GetPheromone(PheromoneType.Exploration) / (float)MAX_PHEROMONES[PheromoneType.Exploration] * 2f;
        red = Math.Max(Math.Min(red, 1), 0.3f);
        float green = GetPheromone(PheromoneType.Food) / (float)MAX_PHEROMONES[PheromoneType.Food] * 0.5f;
        green += GetPheromone(PheromoneType.Hill) / (float)MAX_PHEROMONES[PheromoneType.Hill] * 0.75f;
        green = Math.Max(Math.Min(green, 1), 0.3f);
        float blue = GetPheromone(PheromoneType.Forage) / (float)MAX_PHEROMONES[PheromoneType.Forage] * 2f;
        blue = Math.Max(Math.Min(blue, 1), 0.3f);

        tileMap.SetColor(cellPos, new Color(red, green, blue));
    }
}