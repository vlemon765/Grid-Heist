using UnityEngine;
using TMPro;
using UnityEngine.UI;

public class PlayerGameState : MonoBehaviour
{
    [SerializeField] private MazeGenerator maze;
    [SerializeField] private string copTag = "Cop";
    [SerializeField] private GameObject winText;
    [SerializeField] private GameObject loseText;
    [SerializeField] private GameObject endButton;
    [SerializeField] private GameObject titleButton;
    [SerializeField] private Button solutionButton;
    [SerializeField] private Camera mazeCamera;
    [SerializeField] private TMP_Text collectibleText;

    private GameObject player;
    private bool gameEnded;
    private bool searching;
    private MazeSolver solver;
    private int cameraCullingMask;

    private void Awake()
    {
        if (mazeCamera == null)
        {
            Debug.LogError("PlayerGameState: No maze camera is assigned.", this);
            return;
        }
        cameraCullingMask = mazeCamera.cullingMask;
        mazeCamera.cullingMask = 0;
    }

    private void Start()
    {
        winText.SetActive(false);
        loseText.SetActive(false);
        SetEndButtonsActive(false);
        if (solutionButton == null || mazeCamera == null)
        {
            Debug.LogError("PlayerGameState: Assign the solution button and maze camera.", this);
            if (collectibleText != null)
                collectibleText.text = "Unable to prepare the game. Check the Unity Console.";
            SetEndButtonsActive(true);
            return;
        }
        solutionButton.gameObject.SetActive(false);
        solutionButton.onClick.AddListener(ShowSolution);
        if (collectibleText == null)
            Debug.LogWarning("PlayerGameState: No collectible progress text is assigned.", this);
        if (maze == null)
        {
            SolverError("No maze is assigned.");
            return;
        }
        searching = true;
        solver = gameObject.AddComponent<MazeSolver>();
        solver.Initialize(maze, this);
    }

    private void Update()
    {
        if (gameEnded || searching || maze == null || !maze.IsGenerated)
            return;

        if (collectibleText != null)
        {
            collectibleText.text = maze.CollectiblesPlaced
                ? $"Collectibles: {maze.CollectibleTotal - maze.CollectiblesRemaining}/{maze.CollectibleTotal} - " +
                  (maze.IsExitOpen ? "Exit open!" : "Exit locked")
                : "Collectibles unavailable";
            collectibleText.text += maze.DecoysAvailable
                ? $"\nDecoys: {maze.DecoysRemaining}"
                : "\nDecoys unavailable";
        }

        if (player == null)
        {
            FindPlayer();
            return;
        }

        if (maze.IsExitOpen && maze.WorldToCell(player.transform.position) == maze.ExitCell)
        {
            winText.SetActive(true);
            EndGame();
        }
    }

    private void FindPlayer()
    {
        player = maze.SpawnedPlayer;

        if (player == null)
            return;

        // The player is spawned at runtime, so a small relay on it reports collisions back here.
        PlayerContactRelay relay = player.AddComponent<PlayerContactRelay>();
        relay.Initialize(this);
    }

    public void HandleContact(GameObject other)
    {
        if (!gameEnded && other.CompareTag(copTag))
        {
            if (player == null)
                FindPlayer();

            if (player == null)
            {
                Debug.LogError("PlayerGameState: Cannot end the game without a player.", this);
                return;
            }

            loseText.SetActive(true);
            EndGame();
            solutionButton.gameObject.SetActive(true);
        }
    }

    public void SolverStatus(string message)
    {
        if (collectibleText != null)
            collectibleText.text = message;
        else
            Debug.Log(message, this);
    }

    public void SolverError(string message)
    {
        Debug.LogError("Maze solver: " + message, this);
        SolverStatus(message);
        if (solutionButton != null)
            solutionButton.gameObject.SetActive(false);
        SetEndButtonsActive(true);
    }

    public void SolverReady()
    {
        player = null;
        searching = false;
        mazeCamera.cullingMask = cameraCullingMask;
    }

    public void BeginSolutionReplay()
    {
        loseText.SetActive(false);
        SetEndButtonsActive(false);
        solutionButton.gameObject.SetActive(false);
    }

    public void EndSolutionReplay()
    {
        SetEndButtonsActive(true);
    }

    private void ShowSolution()
    {
        if (gameEnded && solver != null)
            solver.ShowSolution();
    }

    private void OnDestroy()
    {
        if (solutionButton != null)
            solutionButton.onClick.RemoveListener(ShowSolution);
    }

    private void EndGame()
    {
        gameEnded = true;

        // Disable every script on the player (movement, input) except the relay.
        foreach (MonoBehaviour behaviour in player.GetComponents<MonoBehaviour>())
        {
            if (behaviour is PlayerContactRelay)
                continue;

            behaviour.enabled = false;
        }

        // Stop any physics-driven movement or sliding.
        Rigidbody2D body = player.GetComponent<Rigidbody2D>();
        if (body != null)
            body.simulated = false;
        SetEndButtonsActive(true);
    }

    private void SetEndButtonsActive(bool active)
    {
        endButton.SetActive(active);
        titleButton.SetActive(active);
    }
}

public class PlayerContactRelay : MonoBehaviour
{
    private PlayerGameState handler;

    public void Initialize(PlayerGameState owner)
    {
        handler = owner;
    }

    private void OnCollisionEnter2D(Collision2D collision)
    {
        if (handler != null)
            handler.HandleContact(collision.gameObject);
    }

    private void OnTriggerEnter2D(Collider2D other)
    {
        if (handler != null)
            handler.HandleContact(other.gameObject);
    }
}