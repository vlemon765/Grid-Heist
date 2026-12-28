# Grid Heist

Grid Heist is a 2D maze game built with Unity. Collect every item to unlock the exit while avoiding cops that chase and flank the player through the maze.

## Features

- Procedurally generated, fully connected 2D mazes
- Easy, medium, and hard difficulty levels with 1-3 cops
- Collectibles that unlock the exit
- Decoys that distract cops for a limited number of turns
- A-star cop pathfinding with chase, interception, and flanking behavior
- Automatic solvability search and solution replay after a loss
- Keyboard and arrow-key movement

## How to Play

1. Open the menu and choose a difficulty.
2. Move with **WASD** or the **arrow keys**.
3. Collect every collectible.
4. Reach the exit after the exit opens.
5. Avoid touching a cop. When caught, use **Show Solution** to replay a valid route.

Press **Space** to place a decoy on the player's current tile when decoys are available.

## Requirements

- Unity **6000.3.10f1** or a compatible Unity 6 editor
- Windows, macOS, or Linux support through Unity; a Windows build is included in the [Github Releases](https://github.com/vlemon765/Grid-Heist/releases/latest).

## Running the Project

1. Open Unity Hub.
2. Select **Add** and choose the repository folder.
3. Open the project with Unity `6000.3.10f1`.
4. Open `Assets/Scenes/Menu.unity`.
5. Press **Play**.

You can also run the existing Windows build from:

```text
Build/Windows/Grid Heist.exe
```

## Project Structure

- `Assets/Scenes/` - menu and gameplay scenes
- `Assets/Scripts/MazeGenerator.cs` - procedural maze generation and runtime maze state
- `Assets/Scripts/PlayerInput.cs` - grid movement and decoy placement
- `Assets/Scripts/EnemyController.cs` - cop pursuit, interception, and flanking
- `Assets/Scripts/AStarPathfinding.cs` - A-star pathfinding for maze navigation
- `Assets/Scripts/MazeSolver.cs` - playable-maze search and solution replay
- `Assets/Scripts/PlayerGameState.cs` - win, loss, HUD, and end-state handling
- `Assets/Objects/` - player, cop, collectible, decoy, and wall prefabs

## Maze and Difficulty System

The maze generator creates odd-sized grids, carves a connected DFS maze, optionally opens loops and corridors, adds rooms, and places a player, exit, collectibles, cops, and decoys. A random seed can be set in the Inspector to reproduce a layout.

Difficulty controls the number of cops:

| Difficulty | Cops |
| --- | ---: |
| Easy | 1 |
| Medium | 2 |
| Hard | 3 |

Before the game starts, `MazeSolver` searches for a playable route and regenerates the maze if no route is found within its search limits.
