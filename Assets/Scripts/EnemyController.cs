using System.Collections.Generic;
using UnityEngine;

// Cops move after the player does.
public class EnemyController : MonoBehaviour
{
    private const int LookAhead = 3;
    private const int MaxFlankingDetour = 8;
    private const int MaxChaserInterceptionDetour = 2;
    private const float DecoyDetectionDistance = 3f;
    private static readonly List<EnemyController> cops = new List<EnemyController>();

    private MazeGenerator maze;
    private AStarPathfinding pathfinding;
    private PlayerGameState gameState;
    private Vector2Int currentCell;
    private bool ready;

    private void OnEnable()
    {
        if (cops.Count == 0)
            PlayerInput.PlayerMoved += MoveCops;
        cops.Add(this);
    }

    private void Start()
    {
        maze = FindFirstObjectByType<MazeGenerator>();
        gameState = FindFirstObjectByType<PlayerGameState>();
        if (maze == null || !maze.IsGenerated || maze.SpawnedPlayer == null || gameState == null)
        {
            Debug.LogError("EnemyController: A generated maze, player, and game state are required.", this);
            enabled = false;
            return;
        }

        pathfinding = AStarPathfinding.Instance;
        if (pathfinding == null)
            pathfinding = FindFirstObjectByType<AStarPathfinding>() ?? gameObject.AddComponent<AStarPathfinding>();
        pathfinding.Configure(maze);

        currentCell = maze.WorldToCell(transform.position);
        if (!maze.IsWalkable(currentCell))
        {
            Debug.LogError("EnemyController: Cop must start on a walkable maze cell.", this);
            enabled = false;
            return;
        }
        transform.position = maze.CellToWorld(currentCell);
        ready = true;
    }

    private void OnDisable()
    {
        cops.Remove(this);
        if (cops.Count == 0)
            PlayerInput.PlayerMoved -= MoveCops;
    }

    // The closest cop gives chase; the others try to cut the player off.
    private static void MoveCops(Vector2Int playerCell, Vector2Int direction)
    {
        bool hasDecoys = false;
        foreach (EnemyController cop in cops)
        {
            if (!cop.ready)
                continue;

            // Check for a catch before the cop moves away.
            if (cop.currentCell == playerCell)
            {
                cop.gameState.HandleContact(cop.gameObject);
                return;
            }

            hasDecoys |= cop.maze.HasActiveDecoys;
        }

        if (hasDecoys)
        {
            foreach (EnemyController cop in cops)
            {
                if (!cop.ready)
                    continue;

                if (Vector3.Distance(cop.maze.CellToWorld(cop.currentCell), cop.maze.CellToWorld(playerCell)) <= DecoyDetectionDistance)
                {
                    if (cop.MoveToward(playerCell))
                        return;
                }
                else if (cop.maze.TryGetClosestDecoy(cop.currentCell, out Vector2Int decoyCell))
                {
                    if (cop.MoveTowardTarget(decoyCell, playerCell))
                        return;
                }
                else if (cop.MoveToward(playerCell))
                    return;
            }
            return;
        }

        EnemyController chaser = null;
        int shortestPath = int.MaxValue;
        foreach (EnemyController cop in cops)
        {
            if (!cop.ready)
                continue;

            List<Vector2> path = cop.pathfinding.FindPath(cop.currentCell, playerCell);
            if (path.Count > 0 && path.Count < shortestPath)
            {
                shortestPath = path.Count;
                chaser = cop;
            }
        }

        if (chaser == null)
            return;

        // Keep track of where the cops have moved and where they're headed.
        HashSet<Vector2Int> previousCopCells = new HashSet<Vector2Int> { chaser.currentCell };
        HashSet<Vector2Int> assignedTargets = new HashSet<Vector2Int>();
        if (chaser.ChaseOrIntercept(playerCell, direction, shortestPath, assignedTargets))
            return;

        foreach (EnemyController cop in cops)
        {
            if (!cop.ready || cop == chaser)
                continue;

            Vector2Int previousCell = cop.currentCell;
            if (cop.FlankOrChase(playerCell, direction, assignedTargets, previousCopCells))
                return;
            previousCopCells.Add(previousCell);
        }
    }

    private HashSet<Vector2Int> OccupiedCells()
    {
        HashSet<Vector2Int> occupied = new HashSet<Vector2Int>();
        if (!maze.IsExitOpen)
            occupied.Add(maze.ExitCell);

        foreach (EnemyController cop in cops)
        {
            if (cop != this && cop.ready && cop.maze == maze)
                occupied.Add(cop.currentCell);
        }
        return occupied;
    }

    // Try to cut the player off, unless they're close enough to catch directly.
    private bool ChaseOrIntercept(Vector2Int playerCell, Vector2Int direction, int chaseDistance,
        HashSet<Vector2Int> assignedTargets)
    {
        if (chaseDistance > 1)
        {
            HashSet<Vector2Int> blocked = OccupiedCells();
            blocked.Add(playerCell);
            if (TryIntercept(playerCell, direction, blocked, blocked, assignedTargets,
                    out Vector2Int target, out List<Vector2> path) &&
                path.Count > 0 && path.Count <= chaseDistance + MaxChaserInterceptionDetour)
            {
                assignedTargets.Add(target);
                return MoveTo(maze.WorldToCell(path[0]), playerCell);
            }
        }

        return MoveToward(playerCell);
    }

    // Try to get ahead of the player, or follow if there isn't a good way around.
    private bool FlankOrChase(Vector2Int playerCell, Vector2Int direction,
        HashSet<Vector2Int> assignedTargets, HashSet<Vector2Int> previousCopCells)
    {
        HashSet<Vector2Int> blocked = OccupiedCells();
        blocked.Add(playerCell);
        HashSet<Vector2Int> avoidTrail = new HashSet<Vector2Int>(blocked);
        avoidTrail.UnionWith(previousCopCells);

        if (TryIntercept(playerCell, direction, blocked, avoidTrail, assignedTargets,
                out Vector2Int interceptTarget, out List<Vector2> interceptPath))
        {
            assignedTargets.Add(interceptTarget);
            if (interceptPath.Count > 0)
                MoveTo(maze.WorldToCell(interceptPath[0]), playerCell);
            return false;
        }

        List<Vector2> directPath = pathfinding.FindPath(currentCell, playerCell);
        int maxDistance = directPath.Count + MaxFlankingDetour;
        Vector2Int target = playerCell;
        List<Vector2> bestPath = null;
        bool bestIsTimely = false;

        for (int distance = 1; distance <= LookAhead; distance++)
        {
            Vector2Int candidate = playerCell + direction * distance;
            if (!maze.IsWalkable(candidate))
                break;

            ConsiderFlank(candidate, distance, blocked, avoidTrail, assignedTargets, maxDistance,
                ref target, ref bestPath, ref bestIsTimely);
        }

        // Check both sides too.
        Vector2Int side = new Vector2Int(-direction.y, direction.x);
        ConsiderFlank(playerCell + side, 1, blocked, avoidTrail, assignedTargets, maxDistance,
            ref target, ref bestPath, ref bestIsTimely);
        ConsiderFlank(playerCell - side, 1, blocked, avoidTrail, assignedTargets, maxDistance,
            ref target, ref bestPath, ref bestIsTimely);

        // An empty path can mean the cop is already in position.
        if (bestPath != null)
        {
            assignedTargets.Add(target);
            if (bestPath.Count > 0)
                MoveTo(maze.WorldToCell(bestPath[0]), playerCell);
            return false;
        }

        return MoveToward(playerCell);
    }

    // Find a spot on the player's likely route that the cop can reach in time.
    private bool TryIntercept(Vector2Int playerCell, Vector2Int direction, HashSet<Vector2Int> blocked,
        HashSet<Vector2Int> avoidTrail, HashSet<Vector2Int> assignedTargets,
        out Vector2Int target, out List<Vector2> path)
    {
        target = playerCell;
        path = null;
        List<Vector2> playerRoute = PredictPlayerRoute(playerCell, direction);
        if (playerRoute.Count == 0)
            return false;

        int[,] distances = maze.GetDistancesFrom(currentCell, blocked);
        for (int i = 0; i < playerRoute.Count; i++)
        {
            Vector2Int candidate = maze.WorldToCell(playerRoute[i]);
            int copDistance = distances[candidate.x, candidate.y];
            if (copDistance < 0 || copDistance > i + 1 || assignedTargets.Contains(candidate))
                continue;

            List<Vector2> candidatePath = pathfinding.FindPath(currentCell, candidate, blocked);
            if (candidatePath.Count != copDistance)
            {
                Debug.LogError("EnemyController: Could not reconstruct an interception path.", this);
                return false;
            }

            // Take a different route if it doesn't add extra steps.
            if (candidatePath.Count > 0 && !avoidTrail.Contains(candidate))
            {
                List<Vector2> alternatePath = pathfinding.FindPath(currentCell, candidate, avoidTrail);
                if (alternatePath.Count == candidatePath.Count)
                    candidatePath = alternatePath;
            }

            target = candidate;
            path = candidatePath;
            return true;
        }

        return false;
    }

    // Guess where the player is going, starting with their current direction.
    private List<Vector2> PredictPlayerRoute(Vector2Int playerCell, Vector2Int direction)
    {
        List<Vector2> route = new List<Vector2>();
        if (!maze.IsWalkable(maze.ExitCell))
            return route;

        Vector2Int current = playerCell;
        HashSet<Vector2Int> visited = new HashSet<Vector2Int> { playerCell };

        for (int i = 0; i < LookAhead && current != maze.ExitCell; i++)
        {
            Vector2Int next = current + direction;
            if (!maze.IsWalkable(next))
                break;

            route.Add(maze.CellToWorld(next));
            visited.Add(next);
            current = next;
        }

        // Don't double back over the predicted path.
        visited.Remove(current);
        List<Vector2> exitPath = pathfinding.FindPath(current, maze.ExitCell, visited);
        foreach (Vector2 point in exitPath)
        {
            // Stop if the route goes behind the player.
            Vector2Int offset = maze.WorldToCell(point) - playerCell;
            if (offset.x * direction.x + offset.y * direction.y < 0)
                break;

            route.Add(point);
        }
        return route;
    }

    // Prefer spots the cop can reach in time, then the shortest path.
    private void ConsiderFlank(Vector2Int candidate, int playerDistance, HashSet<Vector2Int> blocked,
        HashSet<Vector2Int> avoidTrail, HashSet<Vector2Int> assignedTargets, int maxDistance,
        ref Vector2Int target, ref List<Vector2> bestPath, ref bool bestIsTimely)
    {
        if (!maze.IsWalkable(candidate) || blocked.Contains(candidate) || assignedTargets.Contains(candidate))
            return;

        List<Vector2> path = pathfinding.FindPath(currentCell, candidate, blocked);
        if ((path.Count == 0 && currentCell != candidate) || path.Count > maxDistance)
            return;

        bool isTimely = path.Count <= playerDistance;
        if (bestPath != null &&
            (bestIsTimely && !isTimely ||
             bestIsTimely == isTimely && path.Count >= bestPath.Count))
            return;

        // Take another route if it's just as short.
        if (path.Count > 0 && !avoidTrail.Contains(candidate))
        {
            List<Vector2> alternatePath = pathfinding.FindPath(currentCell, candidate, avoidTrail);
            if (alternatePath.Count == path.Count)
                path = alternatePath;
        }

        target = candidate;
        bestPath = path;
        bestIsTimely = isTimely;
    }

    // Try going around other cops. If that's not possible, follow behind them.
    private bool MoveToward(Vector2Int playerCell)
    {
        return MoveTowardTarget(playerCell, playerCell);
    }

    private bool MoveTowardTarget(Vector2Int targetCell, Vector2Int playerCell)
    {
        HashSet<Vector2Int> blocked = OccupiedCells();
        List<Vector2> path = pathfinding.FindPath(currentCell, targetCell, blocked);
        if (path.Count == 0)
        {
            path = pathfinding.FindPath(currentCell, targetCell);
            if (path.Count > 0 && blocked.Contains(maze.WorldToCell(path[0])))
                return false;
        }
        return path.Count > 0 && MoveTo(maze.WorldToCell(path[0]), playerCell);
    }

    private bool MoveTo(Vector2Int nextCell, Vector2Int playerCell)
    {
        currentCell = nextCell;
        transform.position = maze.CellToWorld(currentCell);
        if (currentCell != playerCell)
            return false;

        gameState.HandleContact(gameObject);
        return true;
    }
}
