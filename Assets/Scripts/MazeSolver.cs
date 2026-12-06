using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class MazeSolver : MonoBehaviour
{
    // Keep searches from holding up the game for too long.
    private const int MaxStatesPerMaze = 5000;
    private const int StatesPerFrame = 30;
    private const int SearchMillisecondsPerFrame = 8;
    private const double MaxSecondsPerMaze = 5;
    private static readonly Vector2Int[] Directions = {
        new Vector2Int(0, 1), new Vector2Int(1, 0),
        new Vector2Int(0, -1), new Vector2Int(-1, 0)
    };

    private MazeGenerator maze;
    private PlayerGameState gameState;
    private Vector2Int[] collectibles;
    private List<State> solution;
    private List<int[,]> goalDistances;

    private struct Decoy
    {
        public Vector2Int Cell;
        public int Turns;
    }

    // One possible point in the game, including the moves that led to it.
    private class State
    {
        public Vector2Int Player;
        public Vector2Int[] Cops;
        public int Collected; // One bit for each collected item.
        public int Remaining;
        public Decoy[] Decoys;
        public State Previous;
        public bool PlaceDecoy;
        public int Steps;
        public int Priority;

        public string Key()
        {
            // This lets us skip a situation we've already checked.
            string key = Player.x + "," + Player.y + ":" + Collected + ":" + Remaining;
            foreach (Vector2Int cop in Cops)
                key += ":" + cop.x + "," + cop.y;
            key += "|";
            foreach (Decoy decoy in Decoys)
                key += decoy.Cell.x + "," + decoy.Cell.y + "," + decoy.Turns + ";";
            return key;
        }
    }

    // Keeps the most promising situations at the front of the search.
    private class StateQueue
    {
        private readonly List<State> heap = new List<State>();
        public int Count => heap.Count;

        public void Add(State state)
        {
            heap.Add(state);
            int i = heap.Count - 1;
            while (i > 0)
            {
                int parent = (i - 1) / 2;
                if (heap[parent].Priority <= state.Priority)
                    break;
                heap[i] = heap[parent];
                i = parent;
            }
            heap[i] = state;
        }

        public State Remove()
        {
            State first = heap[0];
            int last = heap.Count - 1;
            State tail = heap[last];
            heap.RemoveAt(last);
            if (heap.Count == 0)
                return first;
            int i = 0;
            while (true)
            {
                int child = i * 2 + 1;
                if (child >= heap.Count)
                    break;
                if (child + 1 < heap.Count && heap[child + 1].Priority < heap[child].Priority)
                    child++;
                if (heap[child].Priority >= tail.Priority)
                    break;
                heap[i] = heap[child];
                i = child;
            }
            heap[i] = tail;
            return first;
        }
    }

    public void Initialize(MazeGenerator generator, PlayerGameState state)
    {
        maze = generator;
        gameState = state;
        StartCoroutine(FindPlayableMaze());
    }

    private IEnumerator FindPlayableMaze()
    {
        while (true)
        {
            if (!maze.IsGenerated || maze.SpawnedPlayer == null || !maze.CollectiblesPlaced)
            {
                gameState.SolverError("Unable to prepare a maze. Check the Unity Console.");
                if (maze.SpawnedPlayer != null)
                {
                    PlayerInput invalidInput = maze.SpawnedPlayer.GetComponent<PlayerInput>();
                    if (invalidInput != null)
                        invalidInput.enabled = false;
                }
                yield break;
            }

            PlayerInput input = maze.SpawnedPlayer.GetComponent<PlayerInput>();
            if (input == null)
            {
                gameState.SolverError("The player is missing its input component.");
                yield break;
            }
            input.enabled = false;
            gameState.SolverStatus("Finding a solvable maze...");
            // Give the newly spawned cops a frame to finish setting up.
            yield return null;

            // Save distances to each item and the exit to help choose what to try next.
            collectibles = maze.GetCollectibleCells();
            goalDistances = new List<int[,]>();
            foreach (Vector2Int cell in collectibles)
                goalDistances.Add(maze.GetDistancesFrom(cell));
            goalDistances.Add(maze.GetDistancesFrom(maze.ExitCell));
            Vector2Int[] cops = EnemyController.GetCopCells();
            if (cops.Length != GameObject.FindGameObjectsWithTag("Cop").Length)
            {
                gameState.SolverError("A cop could not be initialized. Check the Unity Console.");
                yield break;
            }
            State initial = new State
            {
                Player = maze.WorldToCell(maze.SpawnedPlayer.transform.position),
                Cops = cops,
                Remaining = maze.DecoysAvailable ? maze.DecoysRemaining : 0,
                Decoys = new Decoy[0]
            };
            if (collectibles.Length > 30)
            {
                gameState.SolverError("Too many collectibles for the solver.");
                yield break;
            }
            int allCollected = (1 << collectibles.Length) - 1;
            StateQueue open = new StateQueue();
            HashSet<string> visited = new HashSet<string>();
            AddState(open, visited, initial);
            int explored = 0;
            int exploredThisFrame = 0;
            System.Diagnostics.Stopwatch frameTime = System.Diagnostics.Stopwatch.StartNew();
            State winner = null;
            while (open.Count > 0 && explored < MaxStatesPerMaze &&
                   Time.realtimeSinceStartupAsDouble - maze.GenerationStartedAt < MaxSecondsPerMaze)
            {
                State current = open.Remove();
                if (current.Collected == allCollected && current.Player == maze.ExitCell)
                {
                    winner = current;
                    break;
                }

                // Placing a decoy doesn't move the player or take a turn.
                if (current.Remaining > 0)
                {
                    Decoy[] decoys = new Decoy[current.Decoys.Length + 1];
                    Array.Copy(current.Decoys, decoys, current.Decoys.Length);
                    decoys[decoys.Length - 1] = new Decoy { Cell = current.Player, Turns = maze.DecoyLifetime };
                    AddState(open, visited, new State
                    {
                        Player = current.Player,
                        Cops = current.Cops,
                        Collected = current.Collected,
                        Remaining = current.Remaining - 1,
                        Decoys = decoys,
                        Previous = current,
                        PlaceDecoy = true,
                        Steps = current.Steps
                    });
                }

                foreach (Vector2Int direction in Directions)
                {
                    // Try each open direction, keeping the exit locked until everything is collected.
                    Vector2Int next = current.Player + direction;
                    if (!maze.IsWalkable(next) || (next == maze.ExitCell && current.Collected != allCollected))
                        continue;
                    int collected = current.Collected;
                    for (int i = 0; i < collectibles.Length; i++)
                        if (next == collectibles[i])
                            collected |= 1 << i;

                    // Let the cops respond just as they would during normal play.
                    Vector2Int[] decoyCells = new Vector2Int[current.Decoys.Length];
                    for (int i = 0; i < decoyCells.Length; i++)
                        decoyCells[i] = current.Decoys[i].Cell;
                    if (EnemyController.SimulateTurn(current.Cops, next, direction, collected == allCollected,
                            decoyCells, out Vector2Int[] nextCops))
                        continue;

                    // Decoys lose a turn after the cops move.
                    List<Decoy> remainingDecoys = new List<Decoy>();
                    foreach (Decoy decoy in current.Decoys)
                        if (decoy.Turns > 1)
                            remainingDecoys.Add(new Decoy { Cell = decoy.Cell, Turns = decoy.Turns - 1 });
                    AddState(open, visited, new State
                    {
                        Player = next,
                        Cops = nextCops,
                        Collected = collected,
                        Remaining = current.Remaining,
                        Decoys = remainingDecoys.ToArray(),
                        Previous = current,
                        Steps = current.Steps + 1
                    });
                }

                explored++;
                exploredThisFrame++;
                // Spread the search over multiple frames so the game stays responsive.
                if (exploredThisFrame >= StatesPerFrame || frameTime.ElapsedMilliseconds >= SearchMillisecondsPerFrame)
                {
                    yield return null;
                    exploredThisFrame = 0;
                    frameTime.Restart();
                }
            }

            if (winner != null)
            {
                // Follow the saved moves back to the start, then put them in playing order.
                solution = new List<State>();
                while (winner != null)
                {
                    solution.Add(winner);
                    winner = winner.Previous;
                }
                solution.Reverse();
                gameState.SolverReady();
                input.enabled = true;
                yield break;
            }

            // If we couldn't find a solution within the limits, try a new maze.
            gameState.SolverStatus("Trying another maze...");
            maze.RegenerateForSolver();
            yield return null;
        }
    }

    private void AddState(StateQueue queue, HashSet<string> visited, State state)
    {
        if (!visited.Add(state.Key()))
            return;
        int remaining = 0;
        int closest = int.MaxValue;
        for (int i = 0; i < collectibles.Length; i++)
        {
            if ((state.Collected & (1 << i)) != 0)
                continue;
            remaining++;
            closest = Mathf.Min(closest, goalDistances[i][state.Player.x, state.Player.y]);
        }
        if (remaining == 0)
            closest = goalDistances[collectibles.Length][state.Player.x, state.Player.y];
        // Favor collecting items and moving closer to the next goal.
        state.Priority = state.Steps + remaining * 1000 + closest * 10;
        queue.Add(state);
    }

    public void ShowSolution()
    {
        if (solution == null || solution.Count == 0)
        {
            gameState.SolverError("No saved solution is available.");
            return;
        }
        gameState.BeginSolutionReplay();
        StartCoroutine(Replay());
    }

    private IEnumerator Replay()
    {
        maze.RestoreForReplay(collectibles);
        State initial = solution[0];
        PlayerInput input = maze.SpawnedPlayer.GetComponent<PlayerInput>();
        if (input == null)
        {
            gameState.SolverError("The player is missing its input component.");
            yield break;
        }
        input.ResetForReplay(maze, initial.Player);
        EnemyController.RestoreCopCells(initial.Cops);
        gameState.SolverStatus("Showing a solution...");
        yield return new WaitForSeconds(1f);
        for (int i = 1; i < solution.Count; i++)
        {
            State state = solution[i];
            // Replay the saved actions through the same controls used during play.
            if (state.PlaceDecoy)
            {
                if (!input.ReplayDecoy())
                {
                    gameState.SolverError("Could not place a decoy during the solution replay.");
                    yield break;
                }
            }
            else
            {
                Vector2Int direction = state.Player - solution[i - 1].Player;
                if (!input.ReplayMove(direction))
                {
                    gameState.SolverError("Could not move during the solution replay.");
                    yield break;
                }
                // Stop if the cops don't end up where the saved solution expected.
                Vector2Int[] copCells = EnemyController.GetCopCells();
                if (copCells.Length != state.Cops.Length)
                {
                    gameState.SolverError("Cop positions changed during the solution replay.");
                    yield break;
                }
                for (int j = 0; j < copCells.Length; j++)
                {
                    if (copCells[j] != state.Cops[j])
                    {
                        gameState.SolverError("Cop positions changed during the solution replay.");
                        yield break;
                    }
                }
            }
            yield return new WaitForSeconds(0.35f);
        }
        gameState.SolverStatus("Solution complete!");
        gameState.EndSolutionReplay();
    }
}
