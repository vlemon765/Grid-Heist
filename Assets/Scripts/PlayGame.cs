using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

[RequireComponent(typeof(Button))]

public class PlayGame : MonoBehaviour
{
    private enum PlayMode
    {
        PlayAgain,
        Easy,
        Medium,
        Hard,
        OpenDifficulty,
        ReturnToTitle
    }

    [SerializeField] private PlayMode playMode;
    [SerializeField] private GameObject[] menuObjects;
    [SerializeField] private GameObject[] difficultyButtons;

    public static int? SelectedCopCount { get; private set; }
    private static bool showDifficultyOnMenu;

    private Button button;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetDifficulty()
    {
        SelectedCopCount = null;
        showDifficultyOnMenu = false;
    }

    private void Awake()
    {
        button = GetComponent<Button>();
        button.onClick.AddListener(OnButtonClicked);
        if (playMode == PlayMode.OpenDifficulty && showDifficultyOnMenu)
            ShowDifficulty();
    }

    private void OnDestroy()
    {
        if (button != null)
            button.onClick.RemoveListener(OnButtonClicked);
    }
    public void OnButtonClicked()
    {
        switch (playMode)
        {
            case PlayMode.PlayAgain:
                showDifficultyOnMenu = true;
                SceneManager.LoadScene("Menu");
                return;
            case PlayMode.ReturnToTitle:
                showDifficultyOnMenu = false;
                SelectedCopCount = null;
                SceneManager.LoadScene("Menu");
                return;
            case PlayMode.Easy:
                SelectedCopCount = 1;
                break;
            case PlayMode.Medium:
                SelectedCopCount = 2;
                break;
            case PlayMode.Hard:
                SelectedCopCount = 3;
                break;
            case PlayMode.OpenDifficulty:
                ShowDifficulty();
                return;
            default:
                Debug.LogError("PlayGame: Invalid difficulty selected.", this);
                return;
        }

        SceneManager.LoadScene("Game");
    }

    private void ShowDifficulty()
    {
        if (menuObjects == null || menuObjects.Length == 0 ||
            difficultyButtons == null || difficultyButtons.Length != 3)
        {
            Debug.LogError("PlayGame: Assign the menu objects and three difficulty buttons.", this);
            return;
        }

        foreach (GameObject item in menuObjects)
        {
            if (item == null)
            {
                Debug.LogError("PlayGame: A menu object is missing.", this);
                return;
            }
        }
        foreach (GameObject item in difficultyButtons)
        {
            if (item == null)
            {
                Debug.LogError("PlayGame: A difficulty button is missing.", this);
                return;
            }
        }

        showDifficultyOnMenu = false;
        foreach (GameObject item in difficultyButtons)
            item.SetActive(true);
        foreach (GameObject item in menuObjects)
            item.SetActive(false);
    }
}
