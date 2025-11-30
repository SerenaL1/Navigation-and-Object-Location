using System.Collections.Generic;
using UnityEngine;

public class FrontierDetection : MonoBehaviour
{
    [Header("References")]
    [Tooltip("The occupancy map to detect frontiers in")]
    public OccupancyMapBuilder occupancyGrid;
    
    [Tooltip("Floor detector for determining navigation height")]
    public FloorDetector floorDetector;
    
    [Header("Frontier Detection Settings")]
    [Tooltip("Height above floor to check for frontiers (chest height)")]
    public float navigationHeight = 1.2f;

    [Header("Debug")]
    public bool showDebugGizmos = true;
    public bool logDebugInfo = false;

    private int frameCounter = 0;

    private HashSet<Vector3Int> currentFrontiers = new HashSet<Vector3Int>();

    private HashSet<Vector3Int> visited = new HashSet<Vector3Int>();
    
    private Vector3Int cameraPos;

    public HashSet<Vector3Int> Frontiers => currentFrontiers;
    public List<List<Vector3Int>> FrontierClusters => frontierClusters;
    public int FrontierCount => currentFrontiers.Count;
    public int ClusterCount => frontierClusters.Count;

    void Start()
    {
        if (occupancyGrid == null)
        {
            occupancyGrid = 
        }
    }
}