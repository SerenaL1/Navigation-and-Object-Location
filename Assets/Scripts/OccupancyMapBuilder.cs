using System.Collections.Generic;
using UnityEngine;

public class OccupancyMapBuilder : MonoBehaviour
{
    // Voxel size in meters (0.1m = 10cm grid resolution)
    private const float VOXEL_SIZE = 0.1f;
    
    // Dictionary: Key = voxel position, Value = log-odds occupancy
    private Dictionary<Vector3Int, float> occupancyLogOdds;
    
    // Log-odds values for sensor model (based on inverse sensor model)
    // These are log(p(occupied|z) / p(free|z)) - log(p(occupied) / p(free))
    // Assuming p(occupied) = p(free) = 0.5, the prior term cancels out
    private const float L_OCCUPIED = 0.85f;  // log(0.7/0.3) ≈ 0.85 (confident occupied)
    private const float L_FREE = -0.4f;      // log(0.4/0.6) ≈ -0.4 (likely free)
    private const float L_PRIOR = 0.0f;      // log(0.5/0.5) = 0 (no prior knowledge)
    
    // Thresholds for occupancy determination (converted from probability)
    // 0.7 probability = 0.85 log-odds
    // 0.3 probability = -0.85 log-odds
    private const float OCCUPIED_LOG_ODDS_THRESHOLD = 0.85f;  
    private const float FREE_LOG_ODDS_THRESHOLD = -0.85f;
    
    // For compatibility, probability thresholds
    private const float OCCUPIED_THRESHOLD = 0.7f;
    private const float FREE_THRESHOLD = 0.3f;
    
    private const float MAX_DEPTH = 5.0f;           // Maximum depth to process (meters)
    private const float MIN_DEPTH = 0.2f;           // Minimum depth to process (meters)
    
    // Clamp log-odds to prevent overflow (±5.0 ≈ 99.3% certainty)
    private const float MAX_LOG_ODDS = 5.0f;
    private const float MIN_LOG_ODDS = -5.0f;
    
    // Map bounds for memory management (in voxels)
    private const int MAX_MAP_SIZE = 1000;
    
    // Debug visualization
    private bool enableVisualization = false;
    
    void Start()
    {
        occupancyLogOdds = new Dictionary<Vector3Int, float>();
        Debug.Log("[OccupancyMap] Initialized with voxel size: " + VOXEL_SIZE + "m (log-odds implementation)");
    }
    
    // Convert world position to voxel grid coordinates
    private Vector3Int WorldToVoxel(Vector3 worldPos)
    {
        return new Vector3Int(
            Mathf.RoundToInt(worldPos.x / VOXEL_SIZE),
            Mathf.RoundToInt(worldPos.y / VOXEL_SIZE),
            Mathf.RoundToInt(worldPos.z / VOXEL_SIZE)
        );
    }
    
    // Convert voxel coordinates back to world position
    private Vector3 VoxelToWorld(Vector3Int voxel)
    {
        return new Vector3(
            voxel.x * VOXEL_SIZE,
            voxel.y * VOXEL_SIZE,
            voxel.z * VOXEL_SIZE
        );
    }
    
    // Convert log-odds to probability
    private float LogOddsToProbability(float logOdds)
    {
        return 1.0f - (1.0f / (1.0f + Mathf.Exp(logOdds)));
    }
    
    // Update occupancy using proper log-odds Bayesian update
    // confidence: 0.0 to 1.0, scales the update (accounts for sensor uncertainty with distance)
    public void UpdateOccupancy(Vector3 worldPos, bool isOccupied, float confidence = 1.0f)
    {
        // Validate position is within reasonable bounds
        if (Mathf.Abs(worldPos.x) > MAX_MAP_SIZE * VOXEL_SIZE ||
            Mathf.Abs(worldPos.y) > MAX_MAP_SIZE * VOXEL_SIZE ||
            Mathf.Abs(worldPos.z) > MAX_MAP_SIZE * VOXEL_SIZE)
        {
            return; // Skip points too far from origin
        }
        
        Vector3Int voxel = WorldToVoxel(worldPos);
        
        // Initialize voxel if not seen before
        if (!occupancyLogOdds.ContainsKey(voxel))
        {
            occupancyLogOdds[voxel] = L_PRIOR; // Start at 0 (50% uncertain)
        }
        
        // Log-odds update (proper Bayesian fusion)
        // l_t(x) = l_{t-1}(x) + log(p(x|z) / p(not x|z)) - log(p(x) / p(not x))
        // Since prior is 0.5, the last term is 0
        float update = isOccupied ? L_OCCUPIED : L_FREE;
        occupancyLogOdds[voxel] += update * confidence;
        
        // Clamp to prevent numerical overflow
        occupancyLogOdds[voxel] = Mathf.Clamp(occupancyLogOdds[voxel], MIN_LOG_ODDS, MAX_LOG_ODDS);
    }
    
    // Process entire depth frame (called by DepthImage every 5 frames)
    public void ProcessDepthFrame(DepthImage depthImageScript, Vector3 cameraPos)
    {
        if (depthImageScript == null || depthImageScript.depthWidth == 0 || depthImageScript.depthHeight == 0)
            return;
            
        // Sample depth image sparsely for ray-casting
        int step = 15; // Process every 15th pixel for ray-casting
        int processedPoints = 0;
        
        for (int x = 0; x < depthImageScript.depthWidth; x += step)
        {
            for (int y = 0; y < depthImageScript.depthHeight; y += step)
            {
                float depth = depthImageScript.GetDepth(x, y);
                
                if (depth > MIN_DEPTH && depth < MAX_DEPTH)
                {
                    // Calculate confidence based on distance (closer = more confident)
                    // Linear falloff: 1.0 at MIN_DEPTH, 0.2 at MAX_DEPTH
                    float confidence = 1.0f - 0.8f * ((depth - MIN_DEPTH) / (MAX_DEPTH - MIN_DEPTH));
                    confidence = Mathf.Clamp01(confidence);
                    
                    // Get 3D position of this point
                    Vector3 localVertex = depthImageScript.ComputeVertex(x, y, depth);
                    Vector3 worldVertex = depthImageScript.TransformLocalToWorld(localVertex);

                    // Mark endpoint as occupied with distance-weighted confidence
                    UpdateOccupancy(worldVertex, true, confidence);
                    
                    // Mark ray from camera to point as free space
                    MarkRayAsFree(cameraPos, worldVertex, confidence * 0.5f); // Lower confidence for free space
                    processedPoints++;
                }
            }
        }
        
        // Clean up old entries if map is getting too large
        if (occupancyLogOdds.Count > 10000)
        {
            CleanupOldEntries(cameraPos);
        }
        
        if (Time.frameCount % 300 == 0) // Log every 10 seconds at 30fps
        {
            Debug.Log($"[OccupancyMap] Processed {processedPoints} points, total voxels: {occupancyLogOdds.Count}");
        }
    }
    
    // Mark voxels along ray as free space
    private void MarkRayAsFree(Vector3 start, Vector3 end, float confidence)
    {
        Vector3 direction = (end - start).normalized;
        float distance = Vector3.Distance(start, end);
        
        // Step size for ray marching (slightly smaller than voxel size for accuracy)
        float stepSize = VOXEL_SIZE * 0.8f;
        
        // Don't mark the last few voxels as free (they're near the detected surface)
        // Leave a margin of ~2 voxels before the hit point
        float safeDistance = distance - (VOXEL_SIZE * 2);
        
        for (float t = stepSize; t < safeDistance; t += stepSize)
        {
            Vector3 point = start + direction * t;
            UpdateOccupancy(point, false, confidence); // Mark as free
        }
    }
    
    // Check if a position is safe to navigate to
    public bool IsSafe(Vector3 worldPos)
    {
        Vector3Int voxel = WorldToVoxel(worldPos);
        
        // Check the voxel and its immediate neighbors
        for (int dx = -1; dx <= 1; dx++)
        {
            for (int dy = -1; dy <= 1; dy++)
            {
                for (int dz = -1; dz <= 1; dz++)
                {
                    Vector3Int checkVoxel = voxel + new Vector3Int(dx, dy, dz);
                    
                    if (occupancyLogOdds.ContainsKey(checkVoxel))
                    {
                        float probability = LogOddsToProbability(occupancyLogOdds[checkVoxel]);
                        if (probability >= OCCUPIED_THRESHOLD)
                        {
                            return false; // Occupied voxel nearby
                        }
                    }
                }
            }
        }
        
        return true; // No occupied voxels nearby
    }
    
    // Check if a 2D position is occupied (for ground-level checks)
    public bool IsOccupied(float x, float z)
    {
        // Check multiple height levels around ground
        for (float y = -0.5f; y <= 1.5f; y += 0.5f)
        {
            Vector3 worldPos = new Vector3(x, y, z);
            Vector3Int voxel = WorldToVoxel(worldPos);
            
            if (occupancyLogOdds.ContainsKey(voxel))
            {
                float probability = LogOddsToProbability(occupancyLogOdds[voxel]);
                if (probability >= OCCUPIED_THRESHOLD)
                {
                    return true;
                }
            }
        }
        
        return false; // No obstacles at this x,z position
    }
    
    // Get occupancy probability at position
    public float GetOccupancy(Vector3 worldPos)
    {
        Vector3Int voxel = WorldToVoxel(worldPos);
        
        if (occupancyLogOdds.ContainsKey(voxel))
        {
            return LogOddsToProbability(occupancyLogOdds[voxel]);
        }
        
        return 0.5f; // Return 0.5 for unknown (no data)
    }
    
    // Get all occupied voxels within a radius of a position
    public List<Vector3> GetOccupiedPointsNear(Vector3 center, float radius)
    {
        List<Vector3> occupiedPoints = new List<Vector3>();
        int voxelRadius = Mathf.CeilToInt(radius / VOXEL_SIZE);
        Vector3Int centerVoxel = WorldToVoxel(center);
        
        for (int dx = -voxelRadius; dx <= voxelRadius; dx++)
        {
            for (int dy = -voxelRadius; dy <= voxelRadius; dy++)
            {
                for (int dz = -voxelRadius; dz <= voxelRadius; dz++)
                {
                    Vector3Int voxel = centerVoxel + new Vector3Int(dx, dy, dz);
                    
                    if (occupancyLogOdds.ContainsKey(voxel))
                    {
                        float probability = LogOddsToProbability(occupancyLogOdds[voxel]);
                        if (probability >= OCCUPIED_THRESHOLD)
                        {
                            Vector3 worldPos = VoxelToWorld(voxel);
                            if (Vector3.Distance(worldPos, center) <= radius)
                            {
                                occupiedPoints.Add(worldPos);
                            }
                        }
                    }
                }
            }
        }
        
        return occupiedPoints;
    }
    
    // Clean up voxels far from current position to manage memory
    private void CleanupOldEntries(Vector3 currentPos)
    {
        float cleanupRadius = 20.0f; // Keep voxels within 20 meters
        List<Vector3Int> toRemove = new List<Vector3Int>();
        
        foreach (var kvp in occupancyLogOdds)
        {
            Vector3 worldPos = VoxelToWorld(kvp.Key);
            if (Vector3.Distance(worldPos, currentPos) > cleanupRadius)
            {
                toRemove.Add(kvp.Key);
            }
        }
        
        foreach (var voxel in toRemove)
        {
            occupancyLogOdds.Remove(voxel);
        }
        
        if (toRemove.Count > 0)
        {
            Debug.Log($"[OccupancyMap] Cleaned up {toRemove.Count} distant voxels");
        }
    }
    
    // Clear the entire occupancy map
    public void ClearMap()
    {
        occupancyLogOdds.Clear();
        Debug.Log("[OccupancyMap] Map cleared");
    }
    
    // Enable/disable debug visualization
    public void SetVisualization(bool enable)
    {
        enableVisualization = enable;
    }
    
    // Visualize the occupancy map in Scene view (for debugging)
    void OnDrawGizmos()
    {
        if (!enableVisualization || occupancyLogOdds == null)
            return;
            
        // Draw occupied voxels
        foreach (var kvp in occupancyLogOdds)
        {
            float probability = LogOddsToProbability(kvp.Value);
            Vector3 worldPos = VoxelToWorld(kvp.Key);
            
            if (probability > OCCUPIED_THRESHOLD)
            {
                // Only draw if within view distance
                if (Vector3.Distance(worldPos, transform.position) < 10.0f)
                {
                    // Color gradient: Yellow (0.7) -> Orange (0.85) -> Red (0.99)
                    // Map probability 0.7-1.0 to color gradient 0.0-1.0
                    float colorT = Mathf.InverseLerp(OCCUPIED_THRESHOLD, 0.99f, probability);
                    Gizmos.color = Color.Lerp(Color.yellow, Color.red, colorT);
                    Gizmos.DrawCube(worldPos, Vector3.one * VOXEL_SIZE * 0.8f);
                }
            }
            else if (probability < FREE_THRESHOLD)
            {
                // Only draw free space close to camera
                if (Vector3.Distance(worldPos, transform.position) < 5.0f)
                {
                    Gizmos.color = new Color(0, 1, 0, 0.3f); // Semi-transparent green
                    Gizmos.DrawWireCube(worldPos, Vector3.one * VOXEL_SIZE * 0.5f);
                }
            }
        }
    }
    
    // Get statistics about the map
    public string GetMapStats()
    {
        int occupied = 0;
        int free = 0;
        int unknown = 0;
        
        foreach (var kvp in occupancyLogOdds)
        {
            float probability = LogOddsToProbability(kvp.Value);
            
            if (probability >= OCCUPIED_THRESHOLD)
                occupied++;
            else if (probability <= FREE_THRESHOLD)
                free++;
            else
                unknown++;
        }
        
        return $"Voxels - Occupied: {occupied}, Free: {free}, Unknown: {unknown}, Total: {occupancyLogOdds.Count}";
    }
    
    // Get raw log-odds value (for debugging)
    public float GetLogOdds(Vector3 worldPos)
    {
        Vector3Int voxel = WorldToVoxel(worldPos);
        return occupancyLogOdds.ContainsKey(voxel) ? occupancyLogOdds[voxel] : L_PRIOR;
    }

    public List<Vector3> GetAllOccupiedVoxelPositions()
    {
        List<Vector3> occupiedPositions = new List<Vector3>();
        
        foreach (var kvp in occupancyLogOdds)
        {
            float probability = LogOddsToProbability(kvp.Value);
            
            // Only return voxels with high occupancy probability
            if (probability >= OCCUPIED_THRESHOLD)
            {
                Vector3 worldPos = VoxelToWorld(kvp.Key);
                occupiedPositions.Add(worldPos);
            }
        }
        
        return occupiedPositions;
    }

    public Vector3 VoxelToWorldPublic(Vector3Int voxel)
    {
        return VoxelToWorld(voxel);
    }

    public float LogOddsToProbabilityPublic(float logOdds)
    {
        return LogOddsToProbability(logOdds);
    }
}