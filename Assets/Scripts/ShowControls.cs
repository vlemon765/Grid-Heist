using UnityEngine;
using UnityEngine.UI;

[RequireComponent(typeof(Button))]
public class ShowControls : MonoBehaviour
{
    [SerializeField] private GameObject text;
    [SerializeField] private GameObject otherText;

    private Button button;

    private void Awake()
    {
        button = GetComponent<Button>();
        button.onClick.AddListener(OnButtonClicked);
    }

    private void OnDestroy()
    {
        if (button != null)
            button.onClick.RemoveListener(OnButtonClicked);
    }

    private void OnButtonClicked()
    {
        if (text == null)
        {
            Debug.LogError("Menu text is not assigned!", this);
            return;
        }

        bool show = !text.activeSelf;
        if (otherText != null)
            otherText.SetActive(false);
        text.SetActive(show);
    }
}