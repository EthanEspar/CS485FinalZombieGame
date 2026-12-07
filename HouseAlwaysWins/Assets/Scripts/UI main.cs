using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

public class UImain : MonoBehaviour
{
    [SerializeField] private string sceneToLoad = "Casino";
    [SerializeField] private string titleText = "ZOMBIE GAME";
    [SerializeField] private string subtitleText = "SURVIVE THE CASINO NIGHT";
    [SerializeField] private string startPromptText = "PRESS F TO BEGIN";
    [SerializeField] private string loadingTitleText = "LOADING";
    [SerializeField] private string loadingProgressTextFormat = "Preparing the casino... {0}%";
    [SerializeField] private Texture2D casinoBackground;
    [SerializeField] private Color primaryOrange = new Color(1f, 0.45f, 0.05f, 1f);
    [SerializeField] private Color accentOrange = new Color(1f, 0.67f, 0.2f, 1f);

    private GUIStyle titleStyle;
    private GUIStyle subtitleStyle;
    private GUIStyle promptStyle;
    private GUIStyle loadingStyle;
    private GUIStyle loadingSubStyle;

    private Texture2D pixelTexture;
    private Texture2D gradientTexture;
    private Texture2D glowTexture;

    private AsyncOperation sceneLoadOperation;
    private bool isLoading;

    void Awake()
    {
        InitializeStyles();
        InitializeTextures();
    }

    void InitializeStyles()
    {
        GUIStyle baseLabelStyle = new GUIStyle();

        titleStyle = new GUIStyle(baseLabelStyle)
        {
            alignment = TextAnchor.UpperCenter,
            fontSize = 48,
            fontStyle = FontStyle.Bold,
            normal = { textColor = Color.white }
        };

        subtitleStyle = new GUIStyle(baseLabelStyle)
        {
            alignment = TextAnchor.UpperCenter,
            fontStyle = FontStyle.Normal,
            normal = { textColor = new Color(1f, 0.85f, 0.65f, 1f) }
        };

        promptStyle = new GUIStyle(baseLabelStyle)
        {
            alignment = TextAnchor.MiddleCenter,
            fontStyle = FontStyle.Bold,
            normal = { textColor = accentOrange }
        };

        loadingStyle = new GUIStyle(baseLabelStyle)
        {
            alignment = TextAnchor.MiddleCenter,
            fontStyle = FontStyle.Bold,
            normal = { textColor = Color.white }
        };

        loadingSubStyle = new GUIStyle(baseLabelStyle)
        {
            alignment = TextAnchor.MiddleCenter,
            fontStyle = FontStyle.Normal,
            normal = { textColor = new Color(1f, 0.82f, 0.58f, 1f) }
        };
    }

    void InitializeTextures()
    {
        pixelTexture = new Texture2D(1, 1, TextureFormat.RGBA32, false)
        {
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear
        };
        pixelTexture.SetPixel(0, 0, Color.white);
        pixelTexture.Apply();

        gradientTexture = new Texture2D(1, 128, TextureFormat.RGBA32, false)
        {
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear
        };

        for (int y = 0; y < 128; y++)
        {
            float t = y / 127f;
            Color c = Color.Lerp(new Color(0.06f, 0.02f, 0.01f, 1f), new Color(0.85f, 0.32f, 0.06f, 1f), Mathf.Pow(t, 1.6f));
            gradientTexture.SetPixel(0, y, c);
        }
        gradientTexture.Apply();

        glowTexture = new Texture2D(256, 256, TextureFormat.RGBA32, false)
        {
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear
        };

        Vector2 center = new Vector2(127.5f, 127.5f);
        float maxDist = 127.5f;
        for (int y = 0; y < 256; y++)
        {
            for (int x = 0; x < 256; x++)
            {
                float dist = Vector2.Distance(new Vector2(x, y), center) / maxDist;
                float alpha = Mathf.Clamp01(1f - dist);
                alpha = alpha * alpha;
                glowTexture.SetPixel(x, y, new Color(1f, 0.45f, 0.1f, alpha));
            }
        }
        glowTexture.Apply();
    }

    void Update()
    {
        if (!isLoading && IsStartKeyPressed())
        {
            StartCoroutine(LoadSceneAsync());
        }
    }

    IEnumerator LoadSceneAsync()
    {
        isLoading = true;
        sceneLoadOperation = SceneManager.LoadSceneAsync(sceneToLoad);

        while (sceneLoadOperation != null && !sceneLoadOperation.isDone)
        {
            yield return null;
        }
    }

    bool IsStartKeyPressed()
    {
#if ENABLE_INPUT_SYSTEM
        return Keyboard.current != null && Keyboard.current.fKey.wasPressedThisFrame;
#else
        return Input.GetKeyDown(KeyCode.F);
#endif
    }

    string BuildLoadingProgressText(int progressPercent)
    {
        try
        {
            return string.Format(loadingProgressTextFormat, progressPercent);
        }
        catch
        {
            return $"Preparing the casino... {progressPercent}%";
        }
    }

    void DrawRect(Rect rect, Color color)
    {
        Color previous = GUI.color;
        GUI.color = color;
        GUI.DrawTexture(rect, pixelTexture, ScaleMode.StretchToFill);
        GUI.color = previous;
    }

    void DrawLabelWithShadow(Rect rect, string text, GUIStyle style, Color shadowColor, float shadowOffset)
    {
        Color baseColor = style.normal.textColor;
        style.normal.textColor = shadowColor;
        GUI.Label(new Rect(rect.x + shadowOffset, rect.y + shadowOffset, rect.width, rect.height), text, style);
        style.normal.textColor = baseColor;
        GUI.Label(rect, text, style);
    }

    void OnGUI()
    {
        if (titleStyle == null || subtitleStyle == null || promptStyle == null || loadingStyle == null || loadingSubStyle == null)
        {
            InitializeStyles();
        }

        if (pixelTexture == null || gradientTexture == null || glowTexture == null)
        {
            InitializeTextures();
        }

        titleStyle.fontSize = Mathf.Max(72, Mathf.RoundToInt(Screen.height * 0.15f));
        subtitleStyle.fontSize = Mathf.Max(26, Mathf.RoundToInt(Screen.height * 0.04f));
        promptStyle.fontSize = Mathf.Max(44, Mathf.RoundToInt(Screen.height * 0.08f));
        loadingStyle.fontSize = Mathf.Max(40, Mathf.RoundToInt(Screen.height * 0.06f));
        loadingSubStyle.fontSize = Mathf.Max(22, Mathf.RoundToInt(Screen.height * 0.03f));

        DrawRect(new Rect(0, 0, Screen.width, Screen.height), Color.black);

        if (casinoBackground != null)
        {
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), casinoBackground, ScaleMode.StretchToFill);
            DrawRect(new Rect(0, 0, Screen.width, Screen.height), new Color(0.05f, 0.02f, 0.01f, 0.62f));
        }

        GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), gradientTexture, ScaleMode.StretchToFill);
        GUI.DrawTexture(new Rect(Screen.width * 0.2f, Screen.height * 0.05f, Screen.width * 0.6f, Screen.height * 0.6f), glowTexture, ScaleMode.StretchToFill);
        DrawRect(new Rect(0, 0, Screen.width, 6), primaryOrange);
        DrawRect(new Rect(0, Screen.height - 6, Screen.width, 6), primaryOrange);

        Rect titleRect = new Rect(0, Screen.height * 0.07f, Screen.width, Screen.height * 0.2f);
        DrawLabelWithShadow(titleRect, titleText, titleStyle, new Color(0f, 0f, 0f, 0.85f), 4f);
        GUI.Label(new Rect(0, Screen.height * 0.25f, Screen.width, Screen.height * 0.08f), subtitleText, subtitleStyle);

        if (isLoading)
        {
            DrawRect(new Rect(0, 0, Screen.width, Screen.height), new Color(0f, 0f, 0f, 0.7f));

            float progress = sceneLoadOperation != null
                ? Mathf.Clamp01(sceneLoadOperation.progress / 0.9f)
                : 0f;

            float barWidth = Screen.width * 0.62f;
            float barHeight = Mathf.Max(24f, Screen.height * 0.028f);
            float barX = (Screen.width - barWidth) * 0.5f;
            float barY = Screen.height * 0.67f;

            DrawRect(new Rect(barX, barY, barWidth, barHeight), new Color(0.12f, 0.12f, 0.12f, 0.95f));
            DrawRect(new Rect(barX + 4f, barY + 4f, (barWidth - 8f) * progress, barHeight - 8f), primaryOrange);

            DrawLabelWithShadow(new Rect(0, Screen.height * 0.54f, Screen.width, Screen.height * 0.1f), loadingTitleText, loadingStyle, new Color(0f, 0f, 0f, 0.85f), 3f);
            int progressPercent = Mathf.RoundToInt(progress * 100f);
            string loadingText = BuildLoadingProgressText(progressPercent);
            GUI.Label(new Rect(0, Screen.height * 0.72f, Screen.width, Screen.height * 0.08f), loadingText, loadingSubStyle);

            return;
        }

        float pulse = 0.55f + 0.45f * Mathf.Abs(Mathf.Sin(Time.time * 2.8f));
        Color promptColor = Color.Lerp(new Color(1f, 0.78f, 0.35f, 1f), new Color(1f, 0.45f, 0.1f, 1f), pulse);
        promptColor.a = 0.95f;
        promptStyle.normal.textColor = promptColor;

        DrawLabelWithShadow(new Rect(0, Screen.height * 0.76f, Screen.width, Screen.height * 0.12f), startPromptText, promptStyle, new Color(0f, 0f, 0f, 0.9f), 3f);
    }

    void OnDestroy()
    {
        if (pixelTexture != null)
        {
            Destroy(pixelTexture);
        }

        if (gradientTexture != null)
        {
            Destroy(gradientTexture);
        }

        if (glowTexture != null)
        {
            Destroy(glowTexture);
        }
    }
}
