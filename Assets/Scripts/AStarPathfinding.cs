using System.Collections.Generic;
using UnityEngine;

// A-Star pathfinding for the cops.
public class AStarPathfinding : MonoBehaviour
{
    private MazeGenerator maze;
    [Header("Grid Settings")]
    [SerializeField] private float cellSize = 0.5f;
    [SerializeField] private LayerMask obstacleLayers;
    [SerializeField] private Vector2 gridWorldSize = new Vector2(20f, 20f);
    [SerializeField] private bool showGridGizmos = true;

    [Header("Debug")]
    [SerializeField] private bool showPathGizmos = true;
    private List<Vector2> currentPath = new List<Vector2>();

    private Node[,] grid;
    private int gridSizeX, gridSizeY;
    private Vector2 gridWorldBottomLeft;

    public static AStarPathfinding Instance { get; private set; }

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;

        // Only initialize if grid settings are already configured
        if (gridWorldSize.x > 0 && gridWorldSize.y > 0 && cellSize > 0)
        {
            InitializeGrid();
        }
    }

    public void Configure(float worldSize, float cellSize, LayerMask obstacleLayers)
    {
        this.gridWorldSize = new Vector2(worldSize, worldSize);
        this.cellSize = cellSize;
        this.obstacleLayers = obstacleLayers;
        InitializeGrid();
    }

    // Use the maze layout to find paths for the cops.
    public void Configure(MazeGenerator mazeGenerator)
    {
        maze = mazeGenerator;
    }

    void InitializeGrid()
    {
        gridSizeX = Mathf.RoundToInt(gridWorldSize.x / cellSize);
        gridSizeY = Mathf.RoundToInt(gridWorldSize.y / cellSize);
        gridWorldBottomLeft = (Vector2)transform.position - gridWorldSize / 2f;

        grid = new Node[gridSizeX, gridSizeY];

        for (int x = 0; x < gridSizeX; x++)
        {
            for (int y = 0; y < gridSizeY; y++)
            {
                Vector2 worldPoint = gridWorldBottomLeft + new Vector2(x * cellSize + cellSize / 2f, y * cellSize + cellSize / 2f);
                bool walkable = !Physics2D.OverlapCircle(worldPoint, cellSize / 2f, obstacleLayers);
                grid[x, y] = new Node(walkable, worldPoint, x, y);
            }
        }
    }

    // Update nearby cells when an obstacle changes.
    public void UpdateGridAt(Vector2 worldPosition)
    {
        if (!IsInBounds(worldPosition)) return;

        int x, y;
        WorldToGrid(worldPosition, out x, out y);

        // Check a small area around the obstacle
        int checkRadius = Mathf.CeilToInt(1f / cellSize); // Check ~1 unit radius
        for (int dx = -checkRadius; dx <= checkRadius; dx++)
        {
            for (int dy = -checkRadius; dy <= checkRadius; dy++)
            {
                int nx = x + dx;
                int ny = y + dy;
                if (nx >= 0 && nx < gridSizeX && ny >= 0 && ny < gridSizeY)
                {
                    Vector2 checkPos = gridWorldBottomLeft + new Vector2(nx * cellSize + cellSize / 2f, ny * cellSize + cellSize / 2f);
                    bool walkable = !Physics2D.OverlapCircle(checkPos, cellSize / 2f, obstacleLayers);
                    grid[nx, ny].walkable = walkable;
                }
            }
        }
    }


    // The cops use this to find a path through the maze.
    // The path skips the starting cell and includes each step after it.
    // It can be empty if there is no path or the cop is already at the target.
    public List<Vector2> FindPath(Vector2Int startCell, Vector2Int targetCell,
        ISet<Vector2Int> blockedCells = null)
    {
        return FindMazePath(startCell, targetCell, blockedCells, true);
    }

    public List<Vector2> FindPathWithoutUpdatingGizmos(Vector2Int startCell, Vector2Int targetCell,
        ISet<Vector2Int> blockedCells = null)
    {
        return FindMazePath(startCell, targetCell, blockedCells, false);
    }

    private List<Vector2> FindMazePath(Vector2Int startCell, Vector2Int targetCell,
        ISet<Vector2Int> blockedCells, bool updateGizmos)
    {
        if (maze == null)
        {
            Debug.LogWarning("AStarPathfinding: Configure the maze before finding a path.");
            return new List<Vector2>();
        }

        if (!maze.IsWalkable(startCell) || !maze.IsWalkable(targetCell))
            return new List<Vector2>();

        // Cops can only move up, down, left, or right.
        Vector2Int[] directions = {
            new Vector2Int(0, 1),
            new Vector2Int(1, 0),
            new Vector2Int(0, -1),
            new Vector2Int(-1, 0)
        };

        // gScore tracks steps taken; fScore adds the estimated steps left.
        List<Vector2Int> openSet = new List<Vector2Int> { startCell };
        Dictionary<Vector2Int, Vector2Int> cameFrom = new Dictionary<Vector2Int, Vector2Int>();
        Dictionary<Vector2Int, int> gScore = new Dictionary<Vector2Int, int>
        {
            [startCell] = 0
        };
        Dictionary<Vector2Int, int> fScore = new Dictionary<Vector2Int, int>
        {
            [startCell] = Manhattan(startCell, targetCell)
        };

        while (openSet.Count > 0)
        {
            Vector2Int current = openSet[0];
            int bestF = fScore.ContainsKey(current) ? fScore[current] : int.MaxValue;

            for (int i = 1; i < openSet.Count; i++)
            {
                int candidateF = fScore.ContainsKey(openSet[i]) ? fScore[openSet[i]] : int.MaxValue;
                if (candidateF < bestF)
                {
                    current = openSet[i];
                    bestF = candidateF;
                }
            }

            if (current == targetCell)
            {
                List<Vector2> path = RetraceMazePath(cameFrom, startCell, targetCell);
                if (updateGizmos)
                    currentPath = path;
                return path;
            }

            openSet.Remove(current);

            foreach (Vector2Int direction in directions)
            {
                Vector2Int neighbor = current + direction;
                if (!maze.IsWalkable(neighbor) ||
                    (blockedCells != null && blockedCells.Contains(neighbor)))
                    continue;

                int tentativeG = (gScore.ContainsKey(current) ? gScore[current] : int.MaxValue) + 1;
                int neighborG = gScore.ContainsKey(neighbor) ? gScore[neighbor] : int.MaxValue;

                if (tentativeG < neighborG)
                {
                    cameFrom[neighbor] = current;
                    gScore[neighbor] = tentativeG;
                    fScore[neighbor] = tentativeG + Manhattan(neighbor, targetCell);

                    if (!openSet.Contains(neighbor))
                        openSet.Add(neighbor);
                }
            }
        }

        List<Vector2> emptyPath = new List<Vector2>();
        if (updateGizmos)
            currentPath = emptyPath;
        return emptyPath;
    }

    // Estimate the distance without counting walls.
    private int Manhattan(Vector2Int a, Vector2Int b)
    {
        return Mathf.Abs(a.x - b.x) + Mathf.Abs(a.y - b.y);
    }

    // Work backwards from the target to build the path.
    private List<Vector2> RetraceMazePath(
        Dictionary<Vector2Int, Vector2Int> cameFrom,
        Vector2Int startCell,
        Vector2Int targetCell)
    {
        List<Vector2> path = new List<Vector2>();
        Vector2Int current = targetCell;

        while (current != startCell)
        {
            path.Add(maze.CellToWorld(current));

            if (!cameFrom.TryGetValue(current, out current))
                return new List<Vector2>();
        }

        path.Reverse();
        return path;
    }

    List<Vector2> RetracePath(Node startNode, Node endNode)
    {
        List<Node> path = new List<Node>();
        Node currentNode = endNode;

        while (currentNode != startNode)
        {
            path.Add(currentNode);
            currentNode = currentNode.parent;
        }
        path.Reverse();

        // Convert to world positions and simplify (remove redundant points)
        List<Vector2> worldPath = new List<Vector2>();
        foreach (Node node in path)
        {
            worldPath.Add(node.worldPosition);
        }

        return SimplifyPath(worldPath);
    }

    List<Vector2> SimplifyPath(List<Vector2> path)
    {
        if (path.Count < 3) return path;

        List<Vector2> simplified = new List<Vector2>();
        simplified.Add(path[0]);

        for (int i = 1; i < path.Count - 1; i++)
        {
            Vector2 prev = path[i - 1];
            Vector2 curr = path[i];
            Vector2 next = path[i + 1];

            // Check if three points are collinear (cross product near zero)
            Vector2 dir1 = (curr - prev).normalized;
            Vector2 dir2 = (next - curr).normalized;
            float cross = dir1.x * dir2.y - dir1.y * dir2.x;

            if (Mathf.Abs(cross) > 0.01f) // Not collinear
            {
                simplified.Add(curr);
            }
        }

        simplified.Add(path[path.Count - 1]);
        return simplified;
    }

    // Look for a nearby open spot if the target is blocked.
    Node FindNearestWalkableNode(Node targetNode)
    {
        Queue<Node> queue = new Queue<Node>();
        HashSet<Node> visited = new HashSet<Node>();
        queue.Enqueue(targetNode);
        visited.Add(targetNode);

        while (queue.Count > 0)
        {
            Node current = queue.Dequeue();
            if (current.walkable) return current;

            foreach (Node neighbor in GetNeighbors(current))
            {
                if (!visited.Contains(neighbor))
                {
                    visited.Add(neighbor);
                    queue.Enqueue(neighbor);
                }
            }
        }
        return null;
    }

    Node NodeFromWorldPoint(Vector2 worldPosition)
    {
        if (!IsInBounds(worldPosition)) return null;

        float percentX = (worldPosition.x - gridWorldBottomLeft.x) / gridWorldSize.x;
        float percentY = (worldPosition.y - gridWorldBottomLeft.y) / gridWorldSize.y;
        percentX = Mathf.Clamp01(percentX);
        percentY = Mathf.Clamp01(percentY);

        int x = Mathf.RoundToInt((gridSizeX - 1) * percentX);
        int y = Mathf.RoundToInt((gridSizeY - 1) * percentY);

        return grid[x, y];
    }

    bool IsInBounds(Vector2 worldPosition)
    {
        return worldPosition.x >= gridWorldBottomLeft.x &&
               worldPosition.x <= gridWorldBottomLeft.x + gridWorldSize.x &&
               worldPosition.y >= gridWorldBottomLeft.y &&
               worldPosition.y <= gridWorldBottomLeft.y + gridWorldSize.y;
    }

    void WorldToGrid(Vector2 worldPosition, out int x, out int y)
    {
        float percentX = (worldPosition.x - gridWorldBottomLeft.x) / gridWorldSize.x;
        float percentY = (worldPosition.y - gridWorldBottomLeft.y) / gridWorldSize.y;
        percentX = Mathf.Clamp01(percentX);
        percentY = Mathf.Clamp01(percentY);

        x = Mathf.RoundToInt((gridSizeX - 1) * percentX);
        y = Mathf.RoundToInt((gridSizeY - 1) * percentY);
    }

    List<Node> GetNeighbors(Node node)
    {
        List<Node> neighbors = new List<Node>();

        for (int x = -1; x <= 1; x++)
        {
            for (int y = -1; y <= 1; y++)
            {
                if (x == 0 && y == 0) continue;

                int checkX = node.gridX + x;
                int checkY = node.gridY + y;

                if (checkX >= 0 && checkX < gridSizeX && checkY >= 0 && checkY < gridSizeY)
                {
                    // For diagonal movement, check if we're cutting corners
                    if (x != 0 && y != 0)
                    {
                        // Check adjacent orthogonal cells
                        if (!grid[node.gridX + x, node.gridY].walkable ||
                            !grid[node.gridX, node.gridY + y].walkable)
                        {
                            continue; // Can't cut corners
                        }
                    }
                    neighbors.Add(grid[checkX, checkY]);
                }
            }
        }
        return neighbors;
    }

    int GetDistance(Node a, Node b)
    {
        int dstX = Mathf.Abs(a.gridX - b.gridX);
        int dstY = Mathf.Abs(a.gridY - b.gridY);

        // Octile distance heuristic (for 8-directional movement)
        if (dstX > dstY)
            return 14 * dstY + 10 * (dstX - dstY);
        return 14 * dstX + 10 * (dstY - dstX);
    }

    public List<Vector2> GetCurrentPath() => currentPath;
    public float GetCellSize() => cellSize;

    void OnDrawGizmos()
    {
        if (!showGridGizmos || grid == null) return;

        for (int x = 0; x < gridSizeX; x++)
        {
            for (int y = 0; y < gridSizeY; y++)
            {
                Node node = grid[x, y];
                Gizmos.color = node.walkable ? Color.white : Color.red;
                Gizmos.DrawWireCube(node.worldPosition, Vector3.one * (cellSize - 0.05f));
            }
        }

        if (showPathGizmos && currentPath != null && currentPath.Count > 1)
        {
            Gizmos.color = Color.green;
            for (int i = 0; i < currentPath.Count - 1; i++)
            {
                Gizmos.DrawLine(currentPath[i], currentPath[i + 1]);
                Gizmos.DrawWireSphere(currentPath[i], 0.1f);
            }
            if (currentPath.Count > 0)
                Gizmos.DrawWireSphere(currentPath[currentPath.Count - 1], 0.1f);
        }
    }
}

public class Node
{
    public bool walkable;
    public Vector2 worldPosition;
    public int gridX, gridY;
    public int gCost, hCost;
    public Node parent;

    public Node(bool _walkable, Vector2 _worldPos, int _gridX, int _gridY)
    {
        walkable = _walkable;
        worldPosition = _worldPos;
        gridX = _gridX;
        gridY = _gridY;
    }

    public int fCost => gCost + hCost;
}