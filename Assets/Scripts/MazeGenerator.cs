using System;
using System.Collections.Generic;
using UnityEngine;

// Builds a random, fully connected 2D maze for Grid Heist.
// Cell (0, 0) sits at this GameObject's position, and every cell is either floor or wall.
// The grid data is kept separate from the tile GameObjects, so you can query the layout
// (walkable cells, distances, reachability) without caring what was spawned on screen.
[DefaultExecutionOrder(-100)]
public class MazeGenerator : MonoBehaviour
{
    [Header("Grid")]
    [SerializeField, Min(5)] private int gridWidth = 21;
    [SerializeField, Min(5)] private int gridHeight = 21;
    [SerializeField, Min(0.1f)] private float tileSize = 1f;
    [SerializeField] private bool generateOnStart = true;

    [Header("Random layout")]
    [Tooltip("Use 0 for a new layout each generation. Any other value repeats the same layout.")]
    [SerializeField] private int randomSeed = 0;

    [Tooltip("Percent of possible wall cells between two connected floor cells that will be opened.")]
    [Range(0f, 100f)]
    [SerializeField] private float loopOpeningPercent = 22f;

    [Tooltip("Chance to widen a straight corridor by one tile on either side.")]
    [Range(0f, 100f)]
    [SerializeField] private float corridorWideningPercent = 15f;

    [SerializeField, Min(0)] private int roomCount = 4;
    [SerializeField, Min(2)] private int minRoomSize = 3;
    [SerializeField, Min(2)] private int maxRoomSize = 6;

    [Header("Tile prefabs")]
    [SerializeField] private GameObject wallPrefab;

    [Tooltip("Optional. Leave empty if you use a single background instead of floor tiles.")]
    [SerializeField] private GameObject floorPrefab;

    [Tooltip("Generated tiles are placed under this transform. If empty, a GeneratedMaze child is made under this object.")]
    [SerializeField] private Transform generatedParent;

    [Tooltip("Scales each prefab's X and Y local scale by Tile Size. Keep disabled if your prefabs are already sized for the grid.")]
    [SerializeField] private bool scalePrefabsToTileSize = false;

    [Header("Camera")]
    [Tooltip("Camera to fit to the generated grid. If empty, Camera.main is used.")]
    [SerializeField] private Camera mazeCamera;

    [Tooltip("Move and resize the camera so the full generated grid is visible.")]
    [SerializeField] private bool fitCameraToMaze = true;

    [Tooltip("Extra space around the grid, measured in tile widths.")]
    [SerializeField, Min(0f)] private float cameraPaddingTiles = 1f;

    [Header("Player")]
    [Tooltip("Prefab to spawn as the player.")]
    [SerializeField] private GameObject playerPrefab;

    [Header("Cops")]
    [SerializeField] private GameObject copPrefab;
    [SerializeField, Min(0)] private int copCount = 2;

    [Header("Collectibles")]
    [SerializeField] private GameObject collectiblePrefab;

    [Header("Decoys")]
    [SerializeField] private GameObject decoyPrefab;
    [Tooltip("Number of decoys available.")]
    [SerializeField, Min(0)] private int decoyLimit = 2;
    [Tooltip("Number of player moves each decoy lasts.")]
    [SerializeField, Min(1)] private int decoyLifetime = 3;

    // Results of the most recent generation.
    private int generatedSeed;
    private Vector2Int generatedPlayerSpawnCell;
    private Vector2Int generatedExitCell;
    private bool[,] walkableGrid;
    private int generatedWidth;
    private int generatedHeight;

    // Runtime state.
    private System.Random random;
    private Transform generatedRoot;
    private GameObject spawnedPlayer;
    private GameObject exitBlocker;
    private readonly Dictionary<Vector2Int, GameObject> collectibles = new Dictionary<Vector2Int, GameObject>();
    private bool collectiblesPlaced;
    private int collectibleTotal;
    private readonly List<ActiveDecoy> decoys = new List<ActiveDecoy>();
    private int decoysRemaining;

    private class ActiveDecoy
    {
        public Vector2Int Cell;
        public GameObject Object;
        public int TurnsLeft;
    }

    // Maze nodes live on odd coordinates, so the DFS hops two cells at a time and carves the wall cell in between.
    private static readonly Vector2Int[] MazeDirections =
    {
        new Vector2Int(0, -2),
        new Vector2Int(0, 2),
        new Vector2Int(-2, 0),
        new Vector2Int(2, 0)
    };

    // Normal four-way movement, one cell at a time. No diagonals.
    private static readonly Vector2Int[] TileDirections =
    {
        new Vector2Int(0, -1),
        new Vector2Int(0, 1),
        new Vector2Int(-1, 0),
        new Vector2Int(1, 0)
    };

    public int Width => generatedWidth;
    public int Height => generatedHeight;
    public float TileSize => tileSize;
    public GameObject SpawnedPlayer => spawnedPlayer;
    public Vector2Int ExitCell => generatedExitCell;
    public bool IsGenerated => walkableGrid != null;
    public bool CollectiblesPlaced => collectiblesPlaced;
    public int CollectibleTotal => collectibleTotal;
    public int CollectiblesRemaining => collectibles.Count;
    public bool IsExitOpen => collectiblesPlaced && collectibles.Count == 0;
    public int DecoysRemaining => decoysRemaining;
    public bool DecoysAvailable => decoyPrefab != null;
    public bool HasActiveDecoys => decoys.Count > 0;
    public int DecoyLifetime => decoyLifetime;
    public double GenerationStartedAt { get; private set; }
    public Vector2Int[] GetCollectibleCells()
    {
        Vector2Int[] cells = new Vector2Int[collectibles.Count];
        collectibles.Keys.CopyTo(cells, 0);
        return cells;
    }

    private void Start()
    {
        if (generateOnStart)
        {
            GenerateMaze();
        }
    }

    // Keeps the Inspector values sane. Dimensions are forced odd because the
    // DFS carving only lines up cleanly with an odd-sized grid.
    private void OnValidate()
    {
        gridWidth = Mathf.Max(5, gridWidth | 1);
        gridHeight = Mathf.Max(5, gridHeight | 1);
        tileSize = Mathf.Max(0.1f, tileSize);
        loopOpeningPercent = Mathf.Clamp(loopOpeningPercent, 0f, 100f);
        corridorWideningPercent = Mathf.Clamp(corridorWideningPercent, 0f, 100f);
        roomCount = Mathf.Max(0, roomCount);
        minRoomSize = Mathf.Max(2, minRoomSize);
        maxRoomSize = Mathf.Max(minRoomSize, maxRoomSize);
        cameraPaddingTiles = Mathf.Max(0f, cameraPaddingTiles);
        decoyLimit = Mathf.Max(0, decoyLimit);
        decoyLifetime = Mathf.Max(1, decoyLifetime);
    }

    // Runs the whole pipeline. You can also trigger this from the component's
    // right-click menu in the Inspector.
    [ContextMenu("Generate Maze")]
    public void GenerateMaze()
    {
        GenerateMaze(randomSeed);
    }

    public void RegenerateForSolver()
    {
        GenerateMaze(0);
    }

    private void GenerateMaze(int seed)
    {
        GenerationStartedAt = Time.realtimeSinceStartupAsDouble;
        generatedWidth = Mathf.Max(5, gridWidth | 1);
        generatedHeight = Mathf.Max(5, gridHeight | 1);
        bool difficultySelected = Application.isPlaying && PlayGame.SelectedCopCount.HasValue;
        int selectedCopCount = difficultySelected ? PlayGame.SelectedCopCount.Value : copCount;
        if (difficultySelected && copPrefab == null)
        {
            Debug.LogError("MazeGenerator: Assign a cop prefab to use the selected difficulty.", this);
            return;
        }

        // A seed of 0 means "surprise me", so we build one from the clock.
        generatedSeed = seed == 0
            ? unchecked(Environment.TickCount ^ GetInstanceID())
            : seed;

        random = new System.Random(generatedSeed);
        const int maxDifficultyAttempts = 50;
        bool suitableLayout = false;
        for (int attempt = 0; attempt < (difficultySelected ? maxDifficultyAttempts : 1); attempt++)
        {
            walkableGrid = new bool[generatedWidth, generatedHeight];

            // Order matters here: first a solid maze, then extras layered on top of it.
            CarveConnectedMaze();
            OpenExtraConnections();
            WidenStraightCorridors();
            CarveRooms();
            ChooseExitAndPlayerSpawn();

            if (!difficultySelected ||
                GetSafeCopSpawnCells(new HashSet<Vector2Int> { generatedPlayerSpawnCell, generatedExitCell }).Count >= selectedCopCount)
            {
                suitableLayout = true;
                break;
            }
        }

        if (!suitableLayout)
        {
            walkableGrid = null;
            Debug.LogError($"MazeGenerator: Could not generate a safe maze for {selectedCopCount} cops after {maxDifficultyAttempts} attempts.", this);
            return;
        }

        ValidateGeneratedLayout();

        // Only now do we touch the scene.
        BuildVisuals();
        collectibles.Clear();
        collectiblesPlaced = false;
        collectibleTotal = 0;
        exitBlocker = null;
        decoys.Clear();
        decoysRemaining = decoyLimit;
        if (decoyLimit > 0 && decoyPrefab == null)
            Debug.LogError("MazeGenerator: Assign a decoy prefab before generating the maze.", this);
        PlacePlayer();
        HashSet<Vector2Int> occupiedCells = new HashSet<Vector2Int>
        {
            generatedPlayerSpawnCell,
            generatedExitCell
        };
        PlaceCops(occupiedCells, selectedCopCount);
        PlaceCollectibles(occupiedCells);

        if (fitCameraToMaze)
        {
            FitCameraToMaze();
        }
    }

    // Carves a perfect maze (exactly one path between any two cells) using a
    // depth-first search. It walks across every other cell and knocks out the
    // wall between each pair of nodes it visits.
    private void CarveConnectedMaze()
    {
        Vector2Int start = new Vector2Int(1, 1);
        List<Vector2Int> stack = new List<Vector2Int>();

        walkableGrid[start.x, start.y] = true;
        stack.Add(start);

        while (stack.Count > 0)
        {
            Vector2Int current = stack[stack.Count - 1];

            // Collect the neighbors we haven't carved into yet.
            List<Vector2Int> unvisitedNeighbors = new List<Vector2Int>(4);

            for (int i = 0; i < MazeDirections.Length; i++)
            {
                Vector2Int next = current + MazeDirections[i];

                if (IsInteriorMazeNode(next) && !walkableGrid[next.x, next.y])
                {
                    unvisitedNeighbors.Add(next);
                }
            }

            // Dead end: back up and try from the previous cell.
            if (unvisitedNeighbors.Count == 0)
            {
                stack.RemoveAt(stack.Count - 1);
                continue;
            }

            // Pick a random neighbor and open the wall between us and it.
            Vector2Int chosen = unvisitedNeighbors[random.Next(unvisitedNeighbors.Count)];
            Vector2Int between = new Vector2Int(
                (current.x + chosen.x) / 2,
                (current.y + chosen.y) / 2);

            walkableGrid[between.x, between.y] = true;
            walkableGrid[chosen.x, chosen.y] = true;
            stack.Add(chosen);
        }
    }

    // A "maze node" is a cell on odd coordinates that sits inside the border.
    private bool IsInteriorMazeNode(Vector2Int cell)
    {
        return cell.x >= 1 && cell.x < generatedWidth - 1 &&
               cell.y >= 1 && cell.y < generatedHeight - 1 &&
               cell.x % 2 == 1 && cell.y % 2 == 1;
    }

    // A perfect maze only has one route to anywhere, which gets boring fast.
    // This knocks out some walls that sit between two floor cells, creating
    // loops so the player (and cops) have alternate routes.
    private void OpenExtraConnections()
    {
        List<Vector2Int> candidates = new List<Vector2Int>();

        for (int x = 1; x < generatedWidth - 1; x++)
        {
            for (int y = 1; y < generatedHeight - 1; y++)
            {
                if (walkableGrid[x, y])
                {
                    continue;
                }

                // A wall is a good candidate if floor sits on both sides of it.
                bool joinsHorizontally = walkableGrid[x - 1, y] && walkableGrid[x + 1, y];
                bool joinsVertically = walkableGrid[x, y - 1] && walkableGrid[x, y + 1];

                if (joinsHorizontally || joinsVertically)
                {
                    candidates.Add(new Vector2Int(x, y));
                }
            }
        }

        // Shuffle so we open a random subset rather than always the first few.
        Shuffle(candidates);

        int openingCount = Mathf.RoundToInt(candidates.Count * loopOpeningPercent / 100f);

        // If any loops were asked for and at least one is possible, guarantee one.
        if (loopOpeningPercent > 0f && candidates.Count > 0)
        {
            openingCount = Mathf.Max(1, openingCount);
        }

        for (int i = 0; i < openingCount; i++)
        {
            Vector2Int cell = candidates[i];
            walkableGrid[cell.x, cell.y] = true;
        }
    }

    // Randomly thickens some one-tile corridors by opening a neighboring tile.
    // This only ever adds floor, so it can't break the maze's connectivity.
    private void WidenStraightCorridors()
    {
        if (corridorWideningPercent <= 0f)
        {
            return;
        }

        // Read from a snapshot so tiles we just opened don't trigger more widening in the same pass.
        bool[,] source = (bool[,])walkableGrid.Clone();

        for (int x = 1; x < generatedWidth - 1; x++)
        {
            for (int y = 1; y < generatedHeight - 1; y++)
            {
                // Roll the dice for each floor tile.
                if (!source[x, y] || random.NextDouble() * 100.0 >= corridorWideningPercent)
                {
                    continue;
                }

                // Only widen tiles that are part of a straight corridor, not junctions or corners.
                bool horizontal = source[x - 1, y] && source[x + 1, y] &&
                                  !source[x, y - 1] && !source[x, y + 1];
                bool vertical = source[x, y - 1] && source[x, y + 1] &&
                                !source[x - 1, y] && !source[x + 1, y];

                if (horizontal)
                {
                    // Open one tile above or below.
                    int side = random.Next(2) == 0 ? -1 : 1;
                    walkableGrid[x, y + side] = true;
                }
                else if (vertical)
                {
                    // Open one tile to the left or right.
                    int side = random.Next(2) == 0 ? -1 : 1;
                    walkableGrid[x + side, y] = true;
                }
            }
        }
    }

    // Carves open rectangular rooms into the maze. Each room is anchored on an
    // existing floor cell, so it always overlaps the maze and stays connected.
    private void CarveRooms()
    {
        if (roomCount <= 0)
        {
            return;
        }

        // Rooms can't be bigger than the interior of the grid.
        int largestAllowedSize = Mathf.Min(maxRoomSize,
            Mathf.Min(generatedWidth - 2, generatedHeight - 2));
        int smallestAllowedSize = Mathf.Min(minRoomSize, largestAllowedSize);

        if (largestAllowedSize < 2)
        {
            return;
        }

        for (int room = 0; room < roomCount; room++)
        {
            // Re-collect each time, because earlier rooms add new floor.
            List<Vector2Int> existingFloor = CollectWalkableCells();

            if (existingFloor.Count == 0)
            {
                return;
            }

            Vector2Int anchor = existingFloor[random.Next(existingFloor.Count)];
            int roomWidth = random.Next(smallestAllowedSize, largestAllowedSize + 1);
            int roomHeight = random.Next(smallestAllowedSize, largestAllowedSize + 1);

            // Slide the room around so the anchor lands somewhere inside it,
            // then clamp so the room never touches the outer border.
            int offsetX = random.Next(roomWidth);
            int offsetY = random.Next(roomHeight);
            int left = Mathf.Clamp(anchor.x - offsetX, 1, generatedWidth - roomWidth - 1);
            int bottom = Mathf.Clamp(anchor.y - offsetY, 1, generatedHeight - roomHeight - 1);

            for (int x = left; x < left + roomWidth; x++)
            {
                for (int y = bottom; y < bottom + roomHeight; y++)
                {
                    walkableGrid[x, y] = true;
                }
            }
        }
    }

    // Fisher-Yates shuffle, using our seeded random so results stay repeatable.
    private void Shuffle<T>(List<T> list)
    {
        for (int i = list.Count - 1; i > 0; i--)
        {
            int swapIndex = random.Next(i + 1);

            T temp = list[i];
            list[i] = list[swapIndex];
            list[swapIndex] = temp;
        }
    }

    private List<Vector2Int> CollectWalkableCells()
    {
        List<Vector2Int> cells = new List<Vector2Int>();

        if (walkableGrid == null)
        {
            return cells;
        }

        for (int x = 0; x < generatedWidth; x++)
        {
            for (int y = 0; y < generatedHeight; y++)
            {
                if (walkableGrid[x, y])
                {
                    cells.Add(new Vector2Int(x, y));
                }
            }
        }

        return cells;
    }

    // Picks exactly one exit on the outer border, then puts the player as far
    // from it as possible (measured by walking distance, not straight-line).
    private void ChooseExitAndPlayerSpawn()
    {
        // Wipe out any floor that ended up on the border so the exit we pick
        // below is guaranteed to be the only opening.
        for (int x = 0; x < generatedWidth; x++)
        {
            for (int y = 0; y < generatedHeight; y++)
            {
                bool isBorder =
                    x == 0 || x == generatedWidth - 1 ||
                    y == 0 || y == generatedHeight - 1;

                if (isBorder)
                {
                    walkableGrid[x, y] = false;
                }
            }
        }

        // An exit candidate is a border cell whose inward neighbor is floor.
        List<Vector2Int> exitCandidates = new List<Vector2Int>();

        for (int x = 0; x < generatedWidth; x++)
        {
            for (int y = 0; y < generatedHeight; y++)
            {
                bool isBorder =
                    x == 0 || x == generatedWidth - 1 ||
                    y == 0 || y == generatedHeight - 1;

                // Corners never touch interior floor, so skip them.
                bool isCorner =
                    (x == 0 || x == generatedWidth - 1) &&
                    (y == 0 || y == generatedHeight - 1);

                if (!isBorder || isCorner)
                {
                    continue;
                }

                // The one neighbor that points into the maze.
                Vector2Int inward = new Vector2Int(
                    x == 0 ? 1 : x == generatedWidth - 1 ? generatedWidth - 2 : x,
                    y == 0 ? 1 : y == generatedHeight - 1 ? generatedHeight - 2 : y);

                if (walkableGrid[inward.x, inward.y])
                {
                    exitCandidates.Add(new Vector2Int(x, y));
                }
            }
        }

        if (exitCandidates.Count == 0)
        {
            Debug.LogError("MazeGenerator: Could not find an exit location.", this);
            return;
        }

        // Open exactly one border cell.
        generatedExitCell = exitCandidates[random.Next(exitCandidates.Count)];
        walkableGrid[generatedExitCell.x, generatedExitCell.y] = true;

        // Measure walking distance from the exit to every floor cell.
        int[,] distances = GetDistancesFrom(generatedExitCell);

        int farthestDistance = -1;
        List<Vector2Int> farthestCells = new List<Vector2Int>();

        for (int x = 0; x < generatedWidth; x++)
        {
            for (int y = 0; y < generatedHeight; y++)
            {
                int distance = distances[x, y];

                // -1 means the cell is a wall or unreachable.
                if (distance < 0)
                {
                    continue;
                }

                if (distance > farthestDistance)
                {
                    // New record, so forget the old ties.
                    farthestDistance = distance;
                    farthestCells.Clear();
                    farthestCells.Add(new Vector2Int(x, y));
                }
                else if (distance == farthestDistance)
                {
                    farthestCells.Add(new Vector2Int(x, y));
                }
            }
        }

        // If several cells tie for farthest, pick one at random.
        generatedPlayerSpawnCell = farthestCells[random.Next(farthestCells.Count)];
    }

    // Breadth-first search outward from start. Returns the number of steps to each
    // cell, or -1 for cells that are walls or can't be reached.
    public int[,] GetDistancesFrom(Vector2Int start, ISet<Vector2Int> blockedCells = null)
    {
        int[,] distances = new int[generatedWidth, generatedHeight];

        for (int x = 0; x < generatedWidth; x++)
        {
            for (int y = 0; y < generatedHeight; y++)
            {
                distances[x, y] = -1;
            }
        }

        if (!IsWalkable(start) || (blockedCells != null && blockedCells.Contains(start)))
        {
            Debug.LogWarning("MazeGenerator: Cannot calculate distances from a blocked cell.", this);
            return distances;
        }

        Queue<Vector2Int> queue = new Queue<Vector2Int>();

        queue.Enqueue(start);
        distances[start.x, start.y] = 0;

        while (queue.Count > 0)
        {
            Vector2Int current = queue.Dequeue();

            foreach (Vector2Int direction in TileDirections)
            {
                Vector2Int next = current + direction;

                // Skip walls and cells we've already measured.
                if (!IsWalkable(next) || distances[next.x, next.y] >= 0 ||
                    (blockedCells != null && blockedCells.Contains(next)))
                {
                    continue;
                }

                distances[next.x, next.y] = distances[current.x, current.y] + 1;
                queue.Enqueue(next);
            }
        }

        return distances;
    }

    // Spawns the player prefab at the chosen spawn cell, replacing any previous one.
    private void PlacePlayer()
    {
        // Nothing to spawn if no prefab was assigned.
        if (playerPrefab == null)
        {
            return;
        }

        Vector3 spawnPosition = CellToWorld(generatedPlayerSpawnCell);

        // Get rid of the old player first when regenerating.
        if (spawnedPlayer != null)
        {
            spawnedPlayer.SetActive(false);
            if (Application.isPlaying)
            {
                Destroy(spawnedPlayer);
            }
            else
            {
                DestroyImmediate(spawnedPlayer);
            }
        }

        spawnedPlayer = Instantiate(playerPrefab, spawnPosition, Quaternion.identity);
        spawnedPlayer.name = "Player";

        if (spawnedPlayer.GetComponent<CircleCollider2D>() == null)
        {
            CircleCollider2D collider = spawnedPlayer.AddComponent<CircleCollider2D>();
            collider.radius = Mathf.Min(tileSize * 0.35f, 0.35f);
        }
    }

    private void PlaceCops(HashSet<Vector2Int> occupiedCells, int desiredCopCount)
    {
        foreach (GameObject oldCop in GameObject.FindGameObjectsWithTag("Cop"))
        {
            oldCop.SetActive(false);
            if (Application.isPlaying)
                Destroy(oldCop);
            else
                DestroyImmediate(oldCop);
        }

        if (copPrefab == null || desiredCopCount <= 0)
            return;

        List<Vector2Int> candidates = GetSafeCopSpawnCells(occupiedCells);
        Shuffle(candidates);
        int spawnCount = Mathf.Min(desiredCopCount, candidates.Count);
        if (spawnCount < desiredCopCount)
            Debug.LogWarning($"MazeGenerator: Only {spawnCount} of {desiredCopCount} cops can be placed without trapping the player at the start.", this);

        for (int i = 0; i < spawnCount; i++)
        {
            Vector2Int copCell = candidates[i];
            occupiedCells.Add(copCell);

            GameObject cop = Instantiate(copPrefab, CellToWorld(copCell), Quaternion.identity);
            cop.name = "Cop " + (i + 1);

            if (cop.GetComponent<EnemyController>() == null)
                cop.AddComponent<EnemyController>();

            if (cop.GetComponent<Rigidbody2D>() == null)
            {
                Rigidbody2D body = cop.AddComponent<Rigidbody2D>();
                body.bodyType = RigidbodyType2D.Kinematic;
                body.gravityScale = 0f;
            }

            if (cop.GetComponent<CircleCollider2D>() == null)
            {
                CircleCollider2D collider = cop.AddComponent<CircleCollider2D>();
                collider.isTrigger = true;
                collider.radius = Mathf.Min(tileSize * 0.35f, 0.35f);
            }
        }
    }

    private List<Vector2Int> GetSafeCopSpawnCells(HashSet<Vector2Int> occupiedCells)
    {
        List<Vector2Int> cells = GetWalkableCells();
        int[,] distances = GetDistancesFrom(generatedPlayerSpawnCell,
            new HashSet<Vector2Int> { generatedExitCell });
        int junctionDistance = int.MaxValue;

        foreach (Vector2Int cell in cells)
        {
            int distance = distances[cell.x, cell.y];
            if (distance < 0)
                continue;

            int exits = 0;
            foreach (Vector2Int direction in TileDirections)
            {
                Vector2Int neighbor = cell + direction;
                if (neighbor != generatedExitCell && IsWalkable(neighbor))
                    exits++;
            }

            if (exits >= 3 && distance < junctionDistance)
                junctionDistance = distance;
        }

        if (junctionDistance == int.MaxValue)
            return new List<Vector2Int>();

        const int minimumSafeTurns = 3;
        const int escapeBuffer = 3;
        // Both sides can move one cell per turn, so their distance can shrink by two.
        int safeDistance = 2 * Mathf.Max(minimumSafeTurns, junctionDistance) + escapeBuffer;
        cells.RemoveAll(cell => occupiedCells.Contains(cell) || distances[cell.x, cell.y] < safeDistance);
        return cells;
    }

    private void PlaceCollectibles(HashSet<Vector2Int> occupiedCells)
    {
        CreateExitBlocker();

        if (collectiblePrefab == null)
        {
            Debug.LogError("MazeGenerator: Assign a collectible prefab before generating the maze.", this);
            return;
        }

        List<Vector2Int> availableCells = GetWalkableCells();
        availableCells.RemoveAll(cell => occupiedCells.Contains(cell));
        if (availableCells.Count < 3)
        {
            Debug.LogError("MazeGenerator: Not enough free cells for at least three collectibles.", this);
            return;
        }

        collectibleTotal = random.Next(3, Mathf.Min(5, availableCells.Count) + 1);
        Shuffle(availableCells);
        for (int i = 0; i < collectibleTotal; i++)
        {
            Vector2Int cell = availableCells[i];
            GameObject collectible = Instantiate(collectiblePrefab, CellToWorld(cell), Quaternion.identity, generatedRoot);
            collectibles.Add(cell, collectible);
        }
        collectiblesPlaced = true;
    }

    private void CreateExitBlocker()
    {
        if (wallPrefab != null)
        {
            exitBlocker = Instantiate(wallPrefab, CellToWorld(generatedExitCell), Quaternion.identity, generatedRoot);
            exitBlocker.name = "Locked Exit";
            if (scalePrefabsToTileSize)
            {
                Vector3 prefabScale = wallPrefab.transform.localScale;
                exitBlocker.transform.localScale = new Vector3(
                    prefabScale.x * tileSize, prefabScale.y * tileSize, prefabScale.z);
            }

            SpriteRenderer renderer = exitBlocker.GetComponent<SpriteRenderer>();
            if (renderer != null)
                renderer.color = Color.red;
        }

    }

    public void RestoreForReplay(Vector2Int[] cells)
    {
        foreach (GameObject collectible in collectibles.Values)
        {
            collectible.SetActive(false);
            Destroy(collectible);
        }
        collectibles.Clear();
        foreach (ActiveDecoy decoy in decoys)
        {
            decoy.Object.SetActive(false);
            Destroy(decoy.Object);
        }
        decoys.Clear();
        decoysRemaining = decoyLimit;
        if (exitBlocker == null)
            CreateExitBlocker();
        foreach (Vector2Int cell in cells)
            collectibles.Add(cell, Instantiate(collectiblePrefab, CellToWorld(cell), Quaternion.identity, generatedRoot));
        collectibleTotal = cells.Length;
        collectiblesPlaced = true;
    }

    public void CollectAt(Vector2Int cell)
    {
        if (!collectibles.TryGetValue(cell, out GameObject collectible))
            return;

        collectibles.Remove(cell);
        collectible.SetActive(false);
        Destroy(collectible);

        if (IsExitOpen && exitBlocker != null)
        {
            exitBlocker.SetActive(false);
            Destroy(exitBlocker);
            exitBlocker = null;
        }
    }

    public bool TryPlaceDecoy(Vector2Int cell)
    {
        if (decoysRemaining == 0)
            return false;

        if (decoyPrefab == null)
        {
            Debug.LogError("MazeGenerator: Cannot place a decoy without a prefab.", this);
            return false;
        }

        if (!IsWalkable(cell))
        {
            Debug.LogError("MazeGenerator: Cannot place a decoy outside a walkable cell.", this);
            return false;
        }

        GameObject decoy = Instantiate(decoyPrefab, CellToWorld(cell), Quaternion.identity, generatedRoot);
        decoys.Add(new ActiveDecoy { Cell = cell, Object = decoy, TurnsLeft = decoyLifetime });
        decoysRemaining--;
        return true;
    }

    public void AdvanceDecoys()
    {
        for (int i = decoys.Count - 1; i >= 0; i--)
        {
            ActiveDecoy decoy = decoys[i];
            decoy.TurnsLeft--;
            if (decoy.TurnsLeft > 0)
                continue;

            decoy.Object.SetActive(false);
            Destroy(decoy.Object);
            decoys.RemoveAt(i);
        }
    }

    public bool TryGetClosestDecoy(Vector2Int from, out Vector2Int cell)
    {
        if (decoys.Count == 0)
        {
            cell = default;
            return false;
        }
        return TryGetClosestDecoy(from, ActiveDecoyCells(), out cell);
    }

    private IEnumerable<Vector2Int> ActiveDecoyCells()
    {
        foreach (ActiveDecoy decoy in decoys)
            yield return decoy.Cell;
    }

    public bool TryGetClosestDecoy(Vector2Int from, IEnumerable<Vector2Int> decoyCells,
        out Vector2Int cell)
    {
        cell = default;
        int[,] distances = GetDistancesFrom(from);
        int closestDistance = int.MaxValue;
        foreach (Vector2Int decoy in decoyCells)
        {
            if (!IsWalkable(decoy))
                continue;
            int distance = distances[decoy.x, decoy.y];
            if (distance >= 0 && distance < closestDistance)
            {
                closestDistance = distance;
                cell = decoy;
            }
        }
        return closestDistance != int.MaxValue;
    }

    // True only for a floor cell that is inside the grid.
    public bool IsWalkable(Vector2Int cell)
    {
        return walkableGrid != null &&
               cell.x >= 0 && cell.x < generatedWidth &&
               cell.y >= 0 && cell.y < generatedHeight &&
               walkableGrid[cell.x, cell.y];
    }

    public bool IsInsideGrid(Vector2Int cell)
    {
        return walkableGrid != null &&
               cell.x >= 0 && cell.x < generatedWidth &&
               cell.y >= 0 && cell.y < generatedHeight;
    }

    // Grid coordinate to the world position of that tile's center.
    public Vector3 CellToWorld(Vector2Int cell)
    {
        return transform.TransformPoint(new Vector3(cell.x * tileSize, cell.y * tileSize, 0f));
    }

    // World position to the nearest grid coordinate.
    public Vector2Int WorldToCell(Vector3 worldPosition)
    {
        Vector3 local = transform.InverseTransformPoint(worldPosition);

        return new Vector2Int(
            Mathf.RoundToInt(local.x / tileSize),
            Mathf.RoundToInt(local.y / tileSize));
    }

    // Returns a fresh list of every floor coordinate. Safe to modify.
    public List<Vector2Int> GetWalkableCells()
    {
        return CollectWalkableCells();
    }

    // Picks a random floor cell that isn't in excludedCells (pass null to exclude
    // nothing). Handy for placing cops, items or objectives. Returns false if
    // there's nowhere left to put anything.
    public bool TryGetRandomWalkableCell(ICollection<Vector2Int> excludedCells, out Vector2Int cell)
    {
        cell = Vector2Int.zero;

        if (walkableGrid == null)
        {
            return false;
        }

        List<Vector2Int> candidates = new List<Vector2Int>();

        for (int x = 0; x < generatedWidth; x++)
        {
            for (int y = 0; y < generatedHeight; y++)
            {
                Vector2Int candidate = new Vector2Int(x, y);

                if (walkableGrid[x, y] &&
                    (excludedCells == null || !excludedCells.Contains(candidate)))
                {
                    candidates.Add(candidate);
                }
            }
        }

        if (candidates.Count == 0)
        {
            return false;
        }

        // Fallback in case this gets called before the first generation.
        if (random == null)
        {
            random = new System.Random(generatedSeed);
        }

        cell = candidates[random.Next(candidates.Count)];
        return true;
    }

    // Can you walk from one cell to the other? Four-way movement only.
    public bool IsReachable(Vector2Int from, Vector2Int to)
    {
        if (!IsWalkable(from) || !IsWalkable(to))
        {
            return false;
        }

        bool[,] visited = FloodFill(from, out _);
        return visited[to.x, to.y];
    }

    // Finds the floor cell with the longest walking distance from start.
    public Vector2Int GetFarthestWalkableCell(Vector2Int start)
    {
        if (!IsWalkable(start))
        {
            return start;
        }

        int[,] distances = new int[generatedWidth, generatedHeight];

        for (int x = 0; x < generatedWidth; x++)
        {
            for (int y = 0; y < generatedHeight; y++)
            {
                distances[x, y] = -1;
            }
        }

        Queue<Vector2Int> queue = new Queue<Vector2Int>();
        queue.Enqueue(start);
        distances[start.x, start.y] = 0;

        Vector2Int farthest = start;
        int greatestDistance = 0;

        while (queue.Count > 0)
        {
            Vector2Int current = queue.Dequeue();

            for (int i = 0; i < TileDirections.Length; i++)
            {
                Vector2Int next = current + TileDirections[i];

                if (!IsWalkable(next) || distances[next.x, next.y] >= 0)
                {
                    continue;
                }

                distances[next.x, next.y] = distances[current.x, current.y] + 1;
                queue.Enqueue(next);

                // Remember the furthest cell we've seen so far.
                if (distances[next.x, next.y] > greatestDistance)
                {
                    greatestDistance = distances[next.x, next.y];
                    farthest = next;
                }
            }
        }

        return farthest;
    }

    // True if every floor cell can reach every other one, meaning there are no
    // sealed-off pockets.
    public bool AreAllWalkableCellsConnected()
    {
        if (walkableGrid == null)
        {
            return false;
        }

        Vector2Int firstFloor = new Vector2Int(-1, -1);
        int floorCount = 0;

        // Count the floor and remember any one floor cell to start from.
        for (int x = 0; x < generatedWidth; x++)
        {
            for (int y = 0; y < generatedHeight; y++)
            {
                if (!walkableGrid[x, y])
                {
                    continue;
                }

                floorCount++;

                if (firstFloor.x < 0)
                {
                    firstFloor = new Vector2Int(x, y);
                }
            }
        }

        if (floorCount == 0)
        {
            return false;
        }

        // If flooding from one cell reaches every floor cell, it's all connected.
        FloodFill(firstFloor, out int visitedCount);
        return visitedCount == floorCount;
    }

    // Spreads out from start across all connected floor and reports what it touched.
    private bool[,] FloodFill(Vector2Int start, out int visitedCount)
    {
        bool[,] visited = new bool[generatedWidth, generatedHeight];
        visitedCount = 0;

        if (!IsWalkable(start))
        {
            return visited;
        }

        Queue<Vector2Int> queue = new Queue<Vector2Int>();
        queue.Enqueue(start);
        visited[start.x, start.y] = true;
        visitedCount = 1;

        while (queue.Count > 0)
        {
            Vector2Int current = queue.Dequeue();

            for (int i = 0; i < TileDirections.Length; i++)
            {
                Vector2Int next = current + TileDirections[i];

                if (!IsWalkable(next) || visited[next.x, next.y])
                {
                    continue;
                }

                visited[next.x, next.y] = true;
                visitedCount++;
                queue.Enqueue(next);
            }
        }

        return visited;
    }

    // Sanity checks on the finished layout. Problems show up in the Console
    // instead of silently producing an unwinnable maze.
    private void ValidateGeneratedLayout()
    {
        if (!AreAllWalkableCellsConnected())
        {
            Debug.LogError("MazeGenerator: The generated floor is not fully connected.", this);
            return;
        }

        if (!IsWalkable(generatedPlayerSpawnCell))
        {
            Debug.LogWarning("MazeGenerator: Player spawn cell " + generatedPlayerSpawnCell +
                             " is not a floor tile.", this);
            return;
        }

        if (!IsWalkable(generatedExitCell))
        {
            Debug.LogWarning("MazeGenerator: Exit cell " + generatedExitCell +
                             " is a wall or outside the grid.", this);
        }
        else if (!IsReachable(generatedPlayerSpawnCell, generatedExitCell))
        {
            Debug.LogError("MazeGenerator: The exit cannot be reached from the player spawn.", this);
        }
    }

    // Centers an orthographic 2D camera on the grid and zooms it so every tile fits.
    // The bounds include half a tile past the outer tile centers, so the edges of
    // the border walls aren't clipped.
    private void FitCameraToMaze()
    {
        Camera cam = mazeCamera != null ? mazeCamera : Camera.main;

        if (cam == null)
        {
            Debug.LogWarning("MazeGenerator: No camera is assigned and no MainCamera was found. Assign a camera or tag one MainCamera.", this);
            return;
        }

        if (!cam.orthographic)
        {
            Debug.LogWarning("MazeGenerator: Camera fitting expects an Orthographic camera. Set the camera Projection to Orthographic.", cam);
            return;
        }

        // The midpoint between the first and last tile centers is also the middle of the grid.
        Vector3 gridCenter = transform.TransformPoint(new Vector3(
            (generatedWidth - 1) * tileSize * 0.5f,
            (generatedHeight - 1) * tileSize * 0.5f,
            0f));

        // Slide the camera sideways to the grid center, keeping its distance and rotation.
        float cameraDepth = Vector3.Dot(gridCenter - cam.transform.position, cam.transform.forward);
        cam.transform.position = gridCenter - cam.transform.forward * cameraDepth;

        // The four outer corners of the grid, including the half-tile margin.
        float minX = -tileSize * 0.5f;
        float minY = -tileSize * 0.5f;
        float maxX = (generatedWidth - 0.5f) * tileSize;
        float maxY = (generatedHeight - 0.5f) * tileSize;

        Vector3[] corners =
        {
            transform.TransformPoint(new Vector3(minX, minY, 0f)),
            transform.TransformPoint(new Vector3(minX, maxY, 0f)),
            transform.TransformPoint(new Vector3(maxX, minY, 0f)),
            transform.TransformPoint(new Vector3(maxX, maxY, 0f))
        };

        // Work out how far the grid extends from the center along the camera's
        // own axes, so this still works if the camera or maze is rotated.
        float halfViewWidth = 0f;
        float halfViewHeight = 0f;

        for (int i = 0; i < corners.Length; i++)
        {
            Vector3 offset = corners[i] - gridCenter;

            halfViewWidth = Mathf.Max(halfViewWidth, Mathf.Abs(Vector3.Dot(offset, cam.transform.right)));
            halfViewHeight = Mathf.Max(halfViewHeight, Mathf.Abs(Vector3.Dot(offset, cam.transform.up)));
        }

        // Convert the padding from tiles into world units.
        float tileWorldWidth = Vector3.Distance(
            CellToWorld(Vector2Int.zero), CellToWorld(Vector2Int.right));
        float tileWorldHeight = Vector3.Distance(
            CellToWorld(Vector2Int.zero), CellToWorld(Vector2Int.up));
        float padding = cameraPaddingTiles * Mathf.Max(tileWorldWidth, tileWorldHeight);

        // Orthographic size is half the visible height. If the screen is wider than
        // tall, the width is the limiting side, so divide it by the aspect ratio.
        float safeAspect = Mathf.Max(0.01f, cam.aspect);
        cam.orthographicSize = Mathf.Max(halfViewHeight, halfViewWidth / safeAspect) + padding;
    }

    // Spawns a wall or floor prefab for every cell in the grid.
    private void BuildVisuals()
    {
        EnsureGeneratedRoot();
        ClearGeneratedChildren();

        if (wallPrefab == null)
        {
            Debug.LogWarning("MazeGenerator: No Wall Prefab is assigned. The grid data will still be generated.", this);
        }

        for (int x = 0; x < generatedWidth; x++)
        {
            for (int y = 0; y < generatedHeight; y++)
            {
                Vector2Int cell = new Vector2Int(x, y);
                bool isFloor = walkableGrid[x, y];
                GameObject prefab = isFloor ? floorPrefab : wallPrefab;

                // A missing floor prefab is fine, since some setups use one big background.
                if (prefab == null)
                {
                    continue;
                }

                GameObject tile = Instantiate(prefab, CellToWorld(cell), Quaternion.identity, generatedRoot);
                tile.name = (isFloor ? "Floor_" : "Wall_") + x + "_" + y;

                if (scalePrefabsToTileSize)
                {
                    Vector3 prefabScale = prefab.transform.localScale;

                    tile.transform.localScale = new Vector3(
                        prefabScale.x * tileSize,
                        prefabScale.y * tileSize,
                        prefabScale.z);
                }
            }
        }
    }

    // Finds or creates the parent object that holds all the generated tiles,
    // which keeps the Hierarchy tidy.
    private void EnsureGeneratedRoot()
    {
        if (generatedRoot != null)
        {
            return;
        }

        Transform parent = generatedParent != null ? generatedParent : transform;

        // Reuse an existing one if it's already there.
        generatedRoot = parent.Find("GeneratedMaze");

        if (generatedRoot == null)
        {
            GameObject rootObject = new GameObject("GeneratedMaze");

            generatedRoot = rootObject.transform;
            generatedRoot.SetParent(parent, false);
            generatedRoot.localPosition = Vector3.zero;
            generatedRoot.localRotation = Quaternion.identity;
            generatedRoot.localScale = Vector3.one;
        }
    }

    // Removes tiles from the previous generation. They're detached from the parent
    // first because Destroy waits until the end of the frame, and we don't want
    // old tiles lingering next to the new ones.
    private void ClearGeneratedChildren()
    {
        if (generatedRoot == null)
        {
            return;
        }

        // Loop backwards since we're removing children as we go.
        for (int i = generatedRoot.childCount - 1; i >= 0; i--)
        {
            GameObject child = generatedRoot.GetChild(i).gameObject;

            child.SetActive(false);
            child.transform.SetParent(null);

            if (Application.isPlaying)
            {
                Destroy(child);
            }
            else
            {
                DestroyImmediate(child);
            }
        }
    }

    // Draws gray boxes over the wall cells in the Scene view while this object is
    // selected. Handy for checking the data matches what's on screen.
    private void OnDrawGizmosSelected()
    {
        if (walkableGrid == null)
        {
            return;
        }

        Color oldColor = Gizmos.color;
        Gizmos.color = Color.gray;

        for (int x = 0; x < generatedWidth; x++)
        {
            for (int y = 0; y < generatedHeight; y++)
            {
                if (!walkableGrid[x, y])
                {
                    Gizmos.DrawWireCube(
                        CellToWorld(new Vector2Int(x, y)),
                        new Vector3(tileSize * 0.9f, tileSize * 0.9f, 0.05f));
                }
            }
        }

        Gizmos.color = oldColor;
    }
}