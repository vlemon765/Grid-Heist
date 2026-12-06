using System;
using System.Collections.Generic;
using UnityEngine;

// Cops move after the player does.
public class EnemyController : MonoBehaviour
{
    private const int LookAhead = 3;
    private const int MaxFlankingDetour = 8;
    private const int MaxChaserInterceptionDetour = 2;
    private static readonly List<EnemyController> cops = new List<EnemyController>();

    private MazeGenerator maze;
    private AStarPathfinding pathfinding;
    private PlayerGameState gameState;
    private Vector2Int currentCell;
    private bool ready;

    private sealed class TurnState
    {
        public readonly List<EnemyController> Cops;
        public readonly Vector2Int[] Cells;
        public readonly bool Simulated;
        public readonly bool ExitOpen;
        public readonly IReadOnlyList<Vector2Int> Decoys;

        public TurnState(List<EnemyController> cops, Vector2Int[] cells, bool simulated,
            bool exitOpen, IReadOnlyList<Vector2Int> decoys)
        {
            Cops = cops;
            Cells = cells;
            Simulated = simulated;
            ExitOpen = exitOpen;
            Decoys = decoys;
        }
    }

    private static List<EnemyController> ReadyCops()
    {
        List<EnemyController> result = new List<EnemyController>();
        foreach (EnemyController cop in cops)
            if (cop.ready)
                result.Add(cop);
        return result;
    }

    private static Vector2Int[] CopyCells(List<EnemyController> readyCops)
    {
        Vector2Int[] cells = new Vector2Int[readyCops.Count];
        for (int i = 0; i < cells.Length; i++)
            cells[i] = readyCops[i].currentCell;
        return cells;
    }

    // Cells follow the current order of initialized, enabled cops.
    public static Vector2Int[] GetCopCells()
    {
        return CopyCells(ReadyCops());
    }

    private static void ValidateCells(List<EnemyController> readyCops, Vector2Int[] cells)
    {
        if (cells == null)
            throw new ArgumentNullException(nameof(cells));
        if (cells.Length != readyCops.Count)
            throw new ArgumentException("Expected one cell per initialized cop.", nameof(cells));
        for (int i = 0; i < cells.Length; i++)
            if (!readyCops[i].maze.IsWalkable(cells[i]))
                throw new ArgumentException("Cop cells must be walkable.", nameof(cells));
    }

    // Restore positions without changing the game outcome.
    public static void RestoreCopCells(Vector2Int[] cells)
    {
        List<EnemyController> readyCops = ReadyCops();
        ValidateCells(readyCops, cells);
        for (int i = 0; i < cells.Length; i++)
        {
            readyCops[i].currentCell = cells[i];
            readyCops[i].transform.position = readyCops[i].maze.CellToWorld(cells[i]);
        }
    }

    // The returned array is independent of the supplied cells and live positions.
    public static bool SimulateTurn(Vector2Int[] copCells, Vector2Int playerCell,
        Vector2Int direction, bool exitOpen, IReadOnlyList<Vector2Int> activeDecoyCells,
        out Vector2Int[] nextCopCells)
    {
        List<EnemyController> readyCops = ReadyCops();
        ValidateCells(readyCops, copCells);
        nextCopCells = (Vector2Int[])copCells.Clone();
        return RunTurn(new TurnState(readyCops, nextCopCells, true, exitOpen, activeDecoyCells),
            playerCell, direction);
    }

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
        List<EnemyController> readyCops = ReadyCops();
        RunTurn(new TurnState(readyCops, CopyCells(readyCops), false, false, null),
            playerCell, direction);
    }

    private static bool RunTurn(TurnState state, Vector2Int playerCell, Vector2Int direction)
    {
        bool hasDecoys = false;
        for (int i = 0; i < state.Cops.Count; i++)
        {
            EnemyController cop = state.Cops[i];
            // Check for a catch before the cop moves away.
            if (state.Cells[i] == playerCell)
            {
                if (!state.Simulated)
                    cop.gameState.HandleContact(cop.gameObject);
                return true;
            }

            hasDecoys |= state.Simulated ? state.Decoys != null && state.Decoys.Count > 0 : cop.maze.HasActiveDecoys;
        }

        if (hasDecoys)
        {
            for (int i = 0; i < state.Cops.Count; i++)
            {
                EnemyController cop = state.Cops[i];
                bool found = state.Simulated
                    ? cop.maze.TryGetClosestDecoy(state.Cells[i], state.Decoys, out Vector2Int decoyCell)
                    : cop.maze.TryGetClosestDecoy(state.Cells[i], out decoyCell);
                if (found)
                {
                    if (cop.MoveTowardTarget(state, i, decoyCell, playerCell))
                        return true;
                }
                else if (cop.MoveToward(state, i, playerCell))
                    return true;
            }
            return false;
        }

        int chaser = -1;
        int shortestPath = int.MaxValue;
        for (int i = 0; i < state.Cops.Count; i++)
        {
            EnemyController cop = state.Cops[i];
            List<Vector2> path = cop.FindPath(state, state.Cells[i], playerCell);
            if (path.Count > 0 && path.Count < shortestPath)
            {
                shortestPath = path.Count;
                chaser = i;
            }
        }

        if (chaser < 0)
            return false;

        // Keep track of where the cops have moved and where they're headed.
        HashSet<Vector2Int> previousCopCells = new HashSet<Vector2Int> { state.Cells[chaser] };
        HashSet<Vector2Int> assignedTargets = new HashSet<Vector2Int>();
        if (state.Cops[chaser].ChaseOrIntercept(state, chaser, playerCell, direction, shortestPath, assignedTargets))
            return true;

        for (int i = 0; i < state.Cops.Count; i++)
        {
            if (i == chaser)
                continue;

            Vector2Int previousCell = state.Cells[i];
            if (state.Cops[i].FlankOrChase(state, i, playerCell, direction, assignedTargets, previousCopCells))
                return true;
            previousCopCells.Add(previousCell);
        }
        return false;
    }

    private HashSet<Vector2Int> OccupiedCells(TurnState state, int index)
    {
        HashSet<Vector2Int> occupied = new HashSet<Vector2Int>();
        if (!(state.Simulated ? state.ExitOpen : maze.IsExitOpen))
            occupied.Add(maze.ExitCell);

        for (int i = 0; i < state.Cops.Count; i++)
        {
            if (i != index && state.Cops[i].maze == maze)
                occupied.Add(state.Cells[i]);
        }
        return occupied;
    }

    private List<Vector2> FindPath(TurnState state, Vector2Int start, Vector2Int target,
        ISet<Vector2Int> blocked = null)
    {
        return state.Simulated
            ? pathfinding.FindPathWithoutUpdatingGizmos(start, target, blocked)
            : pathfinding.FindPath(start, target, blocked);
    }

    // Try to cut the player off, unless they're close enough to catch directly.
    private bool ChaseOrIntercept(TurnState state, int index, Vector2Int playerCell, Vector2Int direction, int chaseDistance,
        HashSet<Vector2Int> assignedTargets)
    {
        if (chaseDistance > 1)
        {
            HashSet<Vector2Int> blocked = OccupiedCells(state, index);
            blocked.Add(playerCell);
            if (TryIntercept(state, index, playerCell, direction, blocked, blocked, assignedTargets,
                    out Vector2Int target, out List<Vector2> path) &&
                path.Count > 0 && path.Count <= chaseDistance + MaxChaserInterceptionDetour)
            {
                assignedTargets.Add(target);
                return MoveTo(state, index, maze.WorldToCell(path[0]), playerCell);
            }
        }

        return MoveToward(state, index, playerCell);
    }

    // Try to get ahead of the player, or follow if there isn't a good way around.
    private bool FlankOrChase(TurnState state, int index, Vector2Int playerCell, Vector2Int direction,
        HashSet<Vector2Int> assignedTargets, HashSet<Vector2Int> previousCopCells)
    {
        HashSet<Vector2Int> blocked = OccupiedCells(state, index);
        blocked.Add(playerCell);
        HashSet<Vector2Int> avoidTrail = new HashSet<Vector2Int>(blocked);
        avoidTrail.UnionWith(previousCopCells);

        if (TryIntercept(state, index, playerCell, direction, blocked, avoidTrail, assignedTargets,
                out Vector2Int interceptTarget, out List<Vector2> interceptPath))
        {
            assignedTargets.Add(interceptTarget);
            if (interceptPath.Count > 0)
                MoveTo(state, index, maze.WorldToCell(interceptPath[0]), playerCell);
            return false;
        }

        List<Vector2> directPath = FindPath(state, state.Cells[index], playerCell);
        int maxDistance = directPath.Count + MaxFlankingDetour;
        Vector2Int target = playerCell;
        List<Vector2> bestPath = null;
        bool bestIsTimely = false;

        for (int distance = 1; distance <= LookAhead; distance++)
        {
            Vector2Int candidate = playerCell + direction * distance;
            if (!maze.IsWalkable(candidate))
                break;

            ConsiderFlank(state, index, candidate, distance, blocked, avoidTrail, assignedTargets, maxDistance,
                ref target, ref bestPath, ref bestIsTimely);
        }

        // Check both sides too.
        Vector2Int side = new Vector2Int(-direction.y, direction.x);
        ConsiderFlank(state, index, playerCell + side, 1, blocked, avoidTrail, assignedTargets, maxDistance,
            ref target, ref bestPath, ref bestIsTimely);
        ConsiderFlank(state, index, playerCell - side, 1, blocked, avoidTrail, assignedTargets, maxDistance,
            ref target, ref bestPath, ref bestIsTimely);

        // An empty path can mean the cop is already in position.
        if (bestPath != null)
        {
            assignedTargets.Add(target);
            if (bestPath.Count > 0)
                MoveTo(state, index, maze.WorldToCell(bestPath[0]), playerCell);
            return false;
        }

        return MoveToward(state, index, playerCell);
    }

    // Find a spot on the player's likely route that the cop can reach in time.
    private bool TryIntercept(TurnState state, int index, Vector2Int playerCell, Vector2Int direction, HashSet<Vector2Int> blocked,
        HashSet<Vector2Int> avoidTrail, HashSet<Vector2Int> assignedTargets,
        out Vector2Int target, out List<Vector2> path)
    {
        target = playerCell;
        path = null;
        List<Vector2> playerRoute = PredictPlayerRoute(state, playerCell, direction);
        if (playerRoute.Count == 0)
            return false;

        int[,] distances = maze.GetDistancesFrom(state.Cells[index], blocked);
        for (int i = 0; i < playerRoute.Count; i++)
        {
            Vector2Int candidate = maze.WorldToCell(playerRoute[i]);
            int copDistance = distances[candidate.x, candidate.y];
            if (copDistance < 0 || copDistance > i + 1 || assignedTargets.Contains(candidate))
                continue;

            List<Vector2> candidatePath = FindPath(state, state.Cells[index], candidate, blocked);
            if (candidatePath.Count != copDistance)
            {
                Debug.LogError("EnemyController: Could not reconstruct an interception path.", this);
                return false;
            }

            // Take a different route if it doesn't add extra steps.
            if (candidatePath.Count > 0 && !avoidTrail.Contains(candidate))
            {
                List<Vector2> alternatePath = FindPath(state, state.Cells[index], candidate, avoidTrail);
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
    private List<Vector2> PredictPlayerRoute(TurnState state, Vector2Int playerCell, Vector2Int direction)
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
        List<Vector2> exitPath = FindPath(state, current, maze.ExitCell, visited);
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
    private void ConsiderFlank(TurnState state, int index, Vector2Int candidate, int playerDistance, HashSet<Vector2Int> blocked,
        HashSet<Vector2Int> avoidTrail, HashSet<Vector2Int> assignedTargets, int maxDistance,
        ref Vector2Int target, ref List<Vector2> bestPath, ref bool bestIsTimely)
    {
        if (!maze.IsWalkable(candidate) || blocked.Contains(candidate) || assignedTargets.Contains(candidate))
            return;

        List<Vector2> path = FindPath(state, state.Cells[index], candidate, blocked);
        if ((path.Count == 0 && state.Cells[index] != candidate) || path.Count > maxDistance)
            return;

        bool isTimely = path.Count <= playerDistance;
        if (bestPath != null &&
            (bestIsTimely && !isTimely ||
             bestIsTimely == isTimely && path.Count >= bestPath.Count))
            return;

        // Take another route if it's just as short.
        if (path.Count > 0 && !avoidTrail.Contains(candidate))
        {
            List<Vector2> alternatePath = FindPath(state, state.Cells[index], candidate, avoidTrail);
            if (alternatePath.Count == path.Count)
                path = alternatePath;
        }

        target = candidate;
        bestPath = path;
        bestIsTimely = isTimely;
    }

    // Try going around other cops. If that's not possible, follow behind them.
    private bool MoveToward(TurnState state, int index, Vector2Int playerCell)
    {
        return MoveTowardTarget(state, index, playerCell, playerCell);
    }

    private bool MoveTowardTarget(TurnState state, int index, Vector2Int targetCell, Vector2Int playerCell)
    {
        HashSet<Vector2Int> blocked = OccupiedCells(state, index);
        List<Vector2> path = FindPath(state, state.Cells[index], targetCell, blocked);
        if (path.Count == 0)
        {
            path = FindPath(state, state.Cells[index], targetCell);
            if (path.Count > 0 && blocked.Contains(maze.WorldToCell(path[0])))
                return false;
        }
        return path.Count > 0 && MoveTo(state, index, maze.WorldToCell(path[0]), playerCell);
    }

    private bool MoveTo(TurnState state, int index, Vector2Int nextCell, Vector2Int playerCell)
    {
        state.Cells[index] = nextCell;
        if (!state.Simulated)
        {
            currentCell = nextCell;
            transform.position = maze.CellToWorld(currentCell);
        }
        if (nextCell != playerCell)
            return false;

        if (!state.Simulated)
            gameState.HandleContact(gameObject);
        return true;
    }
}
