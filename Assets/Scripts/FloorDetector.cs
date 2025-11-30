using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// Estimates floor height by sampling occupied voxels in a cylinder below the camera.
public class FloorDetector : MonoBehaviour
{
    [Header("References")]
    [Tooltip("The AR camera")]
    public Camera arCamera;
    
    [Tooltip("reference to existing occupancy grid")]
    public OccupancyMapBuilder occupancyGrid;
    
    [Header("Cylinder Sampling Parameters")]
    [Tooltip("Horizontal radius of cylinder around user (meters)")]
    public float horizontalRadius = 0.5f;
    
    [Tooltip("Minimum distance below camera to consider (meters)")]
    public float minHeightBelowCamera = 0.1f;
    
    [Tooltip("Maximum distance below camera to consider (meters)")]
    public float maxHeightBelowCamera = 2.0f;
    
    [Header("Floor Estimation")]
    [Tooltip("Use lowest 25% of detected heights (more robust)")]
    public bool useRobustEstimation = true;
    
    [Tooltip("Minimum number of voxels needed for valid estimate")]
    public int minVoxelsRequired = 5;
    
    [Header("Temporal Smoothing")]
    [Tooltip("Lower = smoother, Higher = more responsive")]
    [Range(0.01f, 1f)]
    public float smoothingFactor = 0.1f;
    
    [Header("Update Rate")]
    [Tooltip("Update floor estimate every N frames")]
    public int updateEveryNFrames = 10;
    
    [Header("Debug")]
    public bool showDebugGizmos = true;
    public bool logDebugInfo = false;
    
    // Private state
    private float smoothedFloorHeight = 0f;
    private bool isInitialized = false;
    private int frameCounter = 0;
    private List<Vector3> lastCandidateVoxels = new List<Vector3>();
    
    // Public properties
    public float CurrentFloorHeight => smoothedFloorHeight;
    public bool IsFloorDetected => isInitialized;
    public int LastSampleCount => lastCandidateVoxels.Count;
    
    void Start()
    {
        // Find camera if not assigned
        if (arCamera == null)
        {
            arCamera = Camera.main;
            if (arCamera == null)
            {
                Debug.LogError("FloorDetector: No camera assigned!");
            }
        }
        
        // Find occupancy grid if not assigned
        if (occupancyGrid == null)
        {
            occupancyGrid = FindFirstObjectByType<OccupancyMapBuilder>();
            if (occupancyGrid == null)
            {
                Debug.LogError("FloorDetector: No OccupancyMapBuilder found!");
            }
        }
    }
    
    void Update()
    {
        frameCounter++;
        
        // update every N frames
        if (frameCounter >= updateEveryNFrames)
        {
            frameCounter = 0;
            UpdateFloorEstimate();
        }
    }

    void OnGUI()
    {
        // Draw debug info on screen
        GUI.color = Color.white;
        GUIStyle style = new GUIStyle();
        style.fontSize = 24;
        style.normal.textColor = Color.white;
        
        string debugText = "=== FLOOR DETECTOR DEBUG ===\n";
        debugText += $"Camera: {(arCamera != null ? "✓" : "✗")}\n";
        debugText += $"OccupancyGrid: {(occupancyGrid != null ? "✓" : "✗")}\n";
        
        if (occupancyGrid != null)
        {
            List<Vector3> allVoxels = occupancyGrid.GetAllOccupiedVoxelPositions();
            debugText += $"Total Occupied Voxels: {allVoxels.Count}\n";
            debugText += $"Candidate Voxels: {lastCandidateVoxels.Count}\n";
        }
        
        debugText += $"Floor Detected: {isInitialized}\n";
        if (isInitialized)
        {
            debugText += $"Floor Height: {smoothedFloorHeight:F2}m\n";
        }
        
        GUI.Label(new Rect(10, 10, 500, 300), debugText, style);
    }
        
 
    /// Main update - called every N frames

    private void UpdateFloorEstimate()
    {
        if (arCamera == null || occupancyGrid == null)
            return;
        
        // 1. Get voxels in cylinder below camera
        List<Vector3> candidateVoxels = GetVoxelsInCylinder();
        lastCandidateVoxels = candidateVoxels;
        
        // 2. Check if we have enough voxels
        if (candidateVoxels.Count < minVoxelsRequired)
        {
            if (logDebugInfo)
                Debug.LogWarning($"FloorDetector: Only {candidateVoxels.Count} voxels found (need {minVoxelsRequired})");
            return;
        }
        
        // 3. Estimate floor height from voxels
        float newEstimate = EstimateFloorHeight(candidateVoxels);
        
        // 4. Smooth over time
        if (!isInitialized)
        {
            smoothedFloorHeight = newEstimate;
            isInitialized = true;
            if (logDebugInfo)
                Debug.Log($"FloorDetector: Floor initialized at {newEstimate:F2}m");
        }
        else
        {
            smoothedFloorHeight = Mathf.Lerp(smoothedFloorHeight, newEstimate, smoothingFactor);
        }
        
        if (logDebugInfo)
        {
            Debug.Log($"FloorDetector: Floor={smoothedFloorHeight:F2}m, Samples={candidateVoxels.Count}");
        }
    }
    
   
    /// Get all occupied voxels within cylinder below camer by looping through all occupied voxels
    private List<Vector3> GetVoxelsInCylinder()
    {
        List<Vector3> candidateVoxels = new List<Vector3>();
        Vector3 cameraPos = arCamera.transform.position;
        
        // Get ALL occupied voxel positions from your occupancy map
        List<Vector3> allOccupiedVoxels = occupancyGrid.GetAllOccupiedVoxelPositions();
        
        // Check each one to see if it's in the cylinder
        foreach (Vector3 voxelPos in allOccupiedVoxels)
        {
            // Check 1: Is voxel BELOW camera?
            float verticalDistance = cameraPos.y - voxelPos.y;
            if (verticalDistance < minHeightBelowCamera || verticalDistance > maxHeightBelowCamera)
                continue; // Skip - not in vertical range
            
            // Check 2: Is voxel within horizontal radius
            // Calculate distance in X-Z plane only (ignore Y)
            float dx = voxelPos.x - cameraPos.x;
            float dz = voxelPos.z - cameraPos.z;
            float horizontalDistSq = dx * dx + dz * dz;
            
            if (horizontalDistSq <= horizontalRadius * horizontalRadius)
            {
                // This voxel is in the cylinder!
                candidateVoxels.Add(voxelPos);
            }
        }
        
        return candidateVoxels;
    }
    

    /// Estimate floor height from list of voxel positions
    private float EstimateFloorHeight(List<Vector3> voxels)
    {
        // Get just the Y coordinates (heights)
        List<float> heights = new List<float>();
        foreach (Vector3 voxel in voxels)
        {
            heights.Add(voxel.y);
        }
        
        // Sort them from lowest to highest
        heights.Sort();
        
        if (useRobustEstimation)
        {
            // Take only the lowest 25% of heights, so ignores outliers like table legs
            int quarterCount = Mathf.Max(1, heights.Count / 4);
            
            List<float> lowestQuarter = new List<float>();
            for (int i = 0; i < quarterCount; i++)
            {
                lowestQuarter.Add(heights[i]);
            }
            
            heights = lowestQuarter;
        }
        
        // Return the median of these heights
        return GetMedian(heights);
    }
    
    /// Calculate median of a sorted list
    private float GetMedian(List<float> sortedValues)
    {
        if (sortedValues.Count == 0)
            return 0f;
        
        int count = sortedValues.Count;
        
        if (count % 2 == 0)
        {
            // Even number of values: average the two middle ones
            int middle1 = count / 2 - 1;
            int middle2 = count / 2;
            return (sortedValues[middle1] + sortedValues[middle2]) / 2f;
        }
        else
        {
            // Odd number of values: take the middle one
            int middle = count / 2;
            return sortedValues[middle];
        }
    }
    
    /// Get height of a point above the floor
    public float GetHeightAboveFloor(Vector3 worldPosition)
    {
        return worldPosition.y - smoothedFloorHeight;
    }
    
    /// Check if position is at navigation height (chest level)
    public bool IsAtNavigationHeight(Vector3 worldPosition, float navigationHeight = 1.2f, float tolerance = 0.3f)
    {
        float heightAboveFloor = GetHeightAboveFloor(worldPosition);
        return Mathf.Abs(heightAboveFloor - navigationHeight) <= tolerance;
    }
    
    // below are visualization things
    
    private void OnDrawGizmos()
    {
        if (!showDebugGizmos || arCamera == null || !Application.isPlaying)
            return;
        
        Vector3 cameraPos = arCamera.transform.position;
        
        // Draw yellow cylinder showing sampling area
        Gizmos.color = new Color(1f, 1f, 0f, 0.3f);
        DrawCylinder(cameraPos);
        
        // Draw cyan dots for each candidate voxel
        Gizmos.color = Color.cyan;
        foreach (Vector3 voxel in lastCandidateVoxels)
        {
            Gizmos.DrawWireSphere(voxel, 0.05f);
        }
        
        // Draw green floor plane
        if (isInitialized)
        {
            Gizmos.color = new Color(0f, 1f, 0f, 0.5f);
            DrawFloorPlane(cameraPos);
        }
    }
    
    private void DrawCylinder(Vector3 center)
    {
        // Bottom circle
        float bottomY = center.y - maxHeightBelowCamera;
        DrawCircle(new Vector3(center.x, bottomY, center.z), horizontalRadius);
        
        // Top circle
        float topY = center.y - minHeightBelowCamera;
        DrawCircle(new Vector3(center.x, topY, center.z), horizontalRadius);
        
        // Vertical lines connecting top and bottom
        for (int i = 0; i < 8; i++)
        {
            float angle = (i / 8f) * 2f * Mathf.PI;
            float x = Mathf.Cos(angle) * horizontalRadius;
            float z = Mathf.Sin(angle) * horizontalRadius;
            
            Vector3 top = new Vector3(center.x + x, topY, center.z + z);
            Vector3 bottom = new Vector3(center.x + x, bottomY, center.z + z);
            
            Gizmos.DrawLine(top, bottom);
        }
    }
    
    private void DrawCircle(Vector3 center, float radius)
    {
        int segments = 32;
        Vector3 lastPoint = center + new Vector3(radius, 0, 0);
        
        for (int i = 1; i <= segments; i++)
        {
            float angle = (i / (float)segments) * 2f * Mathf.PI;
            Vector3 newPoint = center + new Vector3(
                Mathf.Cos(angle) * radius,
                0,
                Mathf.Sin(angle) * radius
            );
            Gizmos.DrawLine(lastPoint, newPoint);
            lastPoint = newPoint;
        }
    }
    
    private void DrawFloorPlane(Vector3 center)
    {
        float size = 3f;
        int gridSize = 5;
        float step = size / gridSize;
        
        // Draw grid of spheres
        for (int x = -gridSize; x <= gridSize; x++)
        {
            for (int z = -gridSize; z <= gridSize; z++)
            {
                Vector3 pos = new Vector3(
                    center.x + x * step,
                    smoothedFloorHeight,
                    center.z + z * step
                );
                Gizmos.DrawWireSphere(pos, 0.03f);
            }
        }
    }
}
