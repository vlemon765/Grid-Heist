
using UnityEngine;
using UnityEngine.InputSystem;
using System;

public class PlayerInput : MonoBehaviour
{
    public static event Action<Vector2Int, Vector2Int> PlayerMoved;
    [Header("Movement")]
    [SerializeField] private float tileSize = 1f;

    [Header("Maze")]
    [SerializeField] private MazeGenerator mazeGenerator;

    private Controls controls;
    private InputAction placeDecoy;
    private Vector2Int currentCell;

    private void Awake()
    {
        controls = new Controls();
        placeDecoy = controls.Player.Get().AddAction("PlaceDecoy", InputActionType.Button, "<Keyboard>/space");
    }

    private void Start()
    {
        if (mazeGenerator == null)
            mazeGenerator = FindFirstObjectByType<MazeGenerator>();

        if (mazeGenerator == null || !mazeGenerator.IsGenerated)
        {
            Debug.LogError("PlayerInput: No generated MazeGenerator found.", this);
            enabled = false;
            return;
        }

        // Use the actual grid position rather than assuming (0, 0).
        currentCell = mazeGenerator.WorldToCell(transform.position);

        // Match the maze's tile size.
        tileSize = mazeGenerator.TileSize;

        // Snap to the center of the current cell.
        transform.position = mazeGenerator.CellToWorld(currentCell);
    }

    private void OnEnable()
    {
        controls.Player.Move.performed += OnMove;
        placeDecoy.performed += OnPlaceDecoy;
        controls.Player.Enable();
    }

    private void OnDisable()
    {
        controls.Player.Move.performed -= OnMove;
        placeDecoy.performed -= OnPlaceDecoy;
        controls.Player.Disable();
    }

    private void OnDestroy()
    {
        controls?.Dispose();
    }

    private void OnMove(InputAction.CallbackContext context)
    {
        Vector2 input = context.ReadValue<Vector2>();

        // Prevent diagonal movement.
        if (Mathf.Abs(input.x) > Mathf.Abs(input.y))
            input.y = 0;
        else
            input.x = 0;

        if (input == Vector2.zero)
            return;

        Vector2Int direction = new Vector2Int(
            Mathf.RoundToInt(input.x),
            Mathf.RoundToInt(input.y)
        );

        if (direction == Vector2Int.zero)
            return;

        TryMove(direction);
    }

    private bool TryMove(Vector2Int direction)
    {
        Vector2Int nextCell = currentCell + direction;

        // Keep the player out of walls and the locked exit.
        if (!mazeGenerator.IsWalkable(nextCell) ||
            (nextCell == mazeGenerator.ExitCell && !mazeGenerator.IsExitOpen))
            return false;

        // Update the grid position.
        currentCell = nextCell;

        // Move instantly to the exact tile center.
        transform.position = mazeGenerator.CellToWorld(currentCell);
        mazeGenerator.CollectAt(currentCell);
        PlayerMoved?.Invoke(currentCell, direction);
        mazeGenerator.AdvanceDecoys();
        return true;
    }

    private void OnPlaceDecoy(InputAction.CallbackContext context)
    {
        if (mazeGenerator != null && mazeGenerator.IsGenerated)
            mazeGenerator.TryPlaceDecoy(currentCell);
    }

    public void ResetForReplay(MazeGenerator maze, Vector2Int cell)
    {
        mazeGenerator = maze;
        currentCell = cell;
        transform.position = maze.CellToWorld(cell);
    }

    public bool ReplayMove(Vector2Int direction)
    {
        return TryMove(direction);
    }

    public bool ReplayDecoy()
    {
        return mazeGenerator.TryPlaceDecoy(currentCell);
    }
}
