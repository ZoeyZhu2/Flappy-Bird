//gameplay and UI only

using UnityEngine;
using UnityEngine.UI;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using TMPro;
using System.Collections;

public class LogicScript : MonoBehaviour
{
    private int playerScore;
    private int highScore;
    private bool isGameOver = false;
    private float gameOverTime;
    private const float PlayAgainInputDelay = 0.6f; // so a jump-tap in flight doesn't instantly restart

    private PlayerInputActions inputActions;

    [Header("UI")]
    [SerializeField] private Text scoreText;
    [SerializeField] private Text highScoreText;
    [SerializeField] private GameObject gameOverScreen;
    [SerializeField] private Button playAgainButton;
    [SerializeField] private TMP_Text newHighScore;
    [SerializeField] private TMP_Text verifyEmailWarning;
    [SerializeField] private Button resendEmailButton;

    [Header("Guest UI")]
    [SerializeField] private Button openCreateAccount;
    [SerializeField] private Button openSignIn;
    [SerializeField] private Button skipButton;

    [Header("Create Account")]
    [SerializeField] private GameObject createAccountCanvas;
    [SerializeField] private TMP_InputField emailInputC;
    [SerializeField] private TMP_InputField passwordInputC;
    [SerializeField] private TMP_InputField usernameInputC;
    [SerializeField] private Button createAccountButton;
    [SerializeField] private Button closeCreateAccountButton;

    [Header("Sign In")]
    [SerializeField] private GameObject signInCanvas;
    [SerializeField] private TMP_InputField emailInputS;
    [SerializeField] private TMP_InputField passwordInputS;
    [SerializeField] private Button signInButton;
    [SerializeField] private Button closeSignInButton;

    [Header("Audio")]
    [SerializeField] private AudioClip pressSound;
    [SerializeField] private float volume = 1f;

    void Awake()
    {
        inputActions = InputManager.inputActions;

        gameOverScreen.SetActive(false);
        createAccountCanvas.SetActive(false);
        signInCanvas.SetActive(false);

        openCreateAccount.gameObject.SetActive(false);
        openSignIn.gameObject.SetActive(false);
        skipButton.gameObject.SetActive(false);

        newHighScore.gameObject.SetActive(false);
        verifyEmailWarning.gameObject.SetActive(false);
        resendEmailButton.gameObject.SetActive(false);

        verifyEmailWarning.text = "Verify Email to save score to leaderboard!";
    }

    void OnEnable()
    {
        inputActions.UI.PlayAgain.performed += OnPlayAgain;
        inputActions.UI.PlayAgain.Enable();

        if (playAgainButton != null) playAgainButton.onClick.AddListener(RestartGame);

        openCreateAccount.onClick.AddListener(ShowCreateAccount);
        openSignIn.onClick.AddListener(ShowSignIn);
        skipButton.onClick.AddListener(RestartGame);

        createAccountButton.onClick.AddListener(CreateAccount);
        signInButton.onClick.AddListener(SignIn);

        closeCreateAccountButton.onClick.AddListener(() =>
        {
            createAccountCanvas.SetActive(false);
            SetGameplayInput(true);
        });
        closeSignInButton.onClick.AddListener(() =>
        {
            signInCanvas.SetActive(false);
            SetGameplayInput(true);
        });

        resendEmailButton.onClick.AddListener(ResendEmail);
    }

    void OnDisable()
    {
        inputActions.UI.PlayAgain.performed -= OnPlayAgain;

        if (playAgainButton != null) playAgainButton.onClick.RemoveListener(RestartGame);
        openCreateAccount.onClick.RemoveAllListeners();
        openSignIn.onClick.RemoveAllListeners();
        skipButton.onClick.RemoveAllListeners();
        createAccountButton.onClick.RemoveAllListeners();
        signInButton.onClick.RemoveAllListeners();
        closeCreateAccountButton.onClick.RemoveAllListeners();
        closeSignInButton.onClick.RemoveAllListeners();
        resendEmailButton.onClick.RemoveAllListeners();
    }

    void Start()
    {
        playerScore = 0;
        scoreText.text = $"Current Score: {playerScore}";

        if (AuthManager.Instance != null && AuthManager.Instance.IsSignedIn)
        {
            LoadHighScoreFromProfile();
            LoadProfileIfMissing();
        }
        else
        {
            highScoreText.text= "High Score: 0";
        }
    }

    public void AddScore(int amount)
    {
        if (isGameOver) return; // bird can drift through a gap after dying
        playerScore += amount;
        scoreText.text = $"Current Score: {playerScore}";
    }

    public void GameOver()
    {
        if (isGameOver) return; // guard against being triggered twice
        isGameOver = true;
        gameOverTime = Time.unscaledTime;
        gameOverScreen.SetActive(true);

        AudioManager.Instance.MusicPause();
        Time.timeScale = 0f;

        inputActions.Player.Disable();
        inputActions.UI.Pause.Disable();
        inputActions.UI.PlayAgain.Enable();

        PlayerDataManager.Instance.AddRun();

        bool isDaily = GameModeManager.Instance.GetCurrentMode() == GameMode.DailySeed;

        // Compare against the score from *before* this run, so merely tying the old high score
        // isn't reported as a new record.
        int previousHigh = GetCurrentHighScore(isDaily);
        PlayerDataManager.Instance.TryUpdateHighScore(playerScore, isDaily);
        bool isNewHigh = PlayerDataManager.Instance.Profile != null && playerScore > previousHigh;

        var auth = AuthManager.Instance;
        if (auth.IsSignedIn && !auth.IsGuest)
        {
            if (isNewHigh)
            {
                newHighScore.gameObject.SetActive(true);
                newHighScore.text = "NEW HIGH SCORE: " + playerScore;
            }

            // Hidden until we re-check with Firebase, since the cached value is from sign-in time
            verifyEmailWarning.gameObject.SetActive(false);
            resendEmailButton.gameObject.SetActive(false);
            CheckEmailVerification();
        }
        else
        {
            // Guest (anonymous) or not signed in: offer to create an account / sign in
            // so their score isn't lost.
            if (isNewHigh)
            {
                newHighScore.gameObject.SetActive(true);
                newHighScore.text = "NEW HIGH SCORE: " + playerScore;
            }

            if (isNewHigh || !auth.IsSignedIn)
            {
                openCreateAccount.gameObject.SetActive(true);
                openSignIn.gameObject.SetActive(true);
                skipButton.gameObject.SetActive(true);
            }
        }

        highScore = GetCurrentHighScore(isDaily);
        highScoreText.text = (isDaily ? "Daily High Score: " : "High Score: ") + highScore;
    }

    private async void LoadProfileIfMissing()
    {
        if (PlayerDataManager.Instance == null || PlayerDataManager.Instance.Profile != null) return;

        await PlayerDataManager.Instance.EnsureProfileLoaded();
        if (this != null && !isGameOver) LoadHighScoreFromProfile();
    }

    private int GetCurrentHighScore(bool isDaily)
    {
        var profile = PlayerDataManager.Instance.Profile;
        if (profile == null) return 0;

        PlayerDataManager.Instance.RolloverDailyIfNeeded();

        return isDaily ? profile.dailyHighScore : profile.normalHighScore;
    }

    private void LoadHighScoreFromProfile()
    {
        if (AuthManager.Instance == null || GameModeManager.Instance == null)
        {
            highScoreText.text = "High Score: 0";
            return;
        }

        bool isDaily = GameModeManager.Instance.GetCurrentMode() == GameMode.DailySeed;
        highScore = GetCurrentHighScore(isDaily);
        highScoreText.text = (isDaily ? "Daily High Score: " : "High Score: ") + highScore;
    }

    public void RestartGame()
    {
        AudioManager.Instance.PlaySoundFX(pressSound, transform, volume);
        AudioManager.Instance.MusicUnpause();

        Time.timeScale = 1f;
        SceneManager.LoadScene(SceneManager.GetActiveScene().name);
    }

    private async void CreateAccount()
    {
        bool success = await AuthManager.Instance.CreateAccount(
            emailInputC.text,
            passwordInputC.text,
            usernameInputC.text
        );

        if (success)
        {
            createAccountCanvas.SetActive(false);
            openCreateAccount.gameObject.SetActive(false);
            openSignIn.gameObject.SetActive(false);
            skipButton.gameObject.SetActive(false);

            LoadHighScoreFromProfile();
        }
    }

    private async void SignIn()
    {
        bool success = await AuthManager.Instance.SignIn(
            emailInputS.text,
            passwordInputS.text
        );

        if (success)
        {
            signInCanvas.SetActive(false);
            openCreateAccount.gameObject.SetActive(false);
            openSignIn.gameObject.SetActive(false);
            skipButton.gameObject.SetActive(false);

            LoadHighScoreFromProfile();
        }
    }

    private void ShowCreateAccount()
    {
        createAccountCanvas.SetActive(true);
        SetGameplayInput(false);
    }

    private void ShowSignIn()
    {
        signInCanvas.SetActive(true);
        SetGameplayInput(false);
    }

    // Once the run has ended GameOver() keeps gameplay/pause input off on purpose,
    // so popups must not turn it back on.
    private void SetGameplayInput(bool enabled)
    {
        if (isGameOver) return;

        if (enabled)
        {
            inputActions.Player.Enable();
            inputActions.UI.Pause.Enable();
        }
        else
        {
            inputActions.Player.Disable();
            inputActions.UI.Pause.Disable();
        }
    }

    private void OnPlayAgain(InputAction.CallbackContext ctx)
    {
        if (!isGameOver || !ctx.performed) return;

        // PlayAgain is bound to any key / any tap. Ignore it while typing in a sign-in popup,
        // when the tap landed on a UI control, or right after dying.
        if (createAccountCanvas.activeSelf || signInCanvas.activeSelf) return;
        if (Time.unscaledTime - gameOverTime < PlayAgainInputDelay) return;
        if (IsPointerOverUI()) return;

        RestartGame();
    }

    private bool IsPointerOverUI()
    {
        var eventSystem = UnityEngine.EventSystems.EventSystem.current;
        return eventSystem != null && eventSystem.IsPointerOverGameObject();
    }

    private async void CheckEmailVerification()
    {
        await AuthManager.Instance.RefreshEmailVerified();

        if (!isGameOver || AuthManager.Instance.IsGuest) return;

        bool needsVerify = !AuthManager.Instance.IsEmailVerified;
        verifyEmailWarning.gameObject.SetActive(needsVerify);
        resendEmailButton.gameObject.SetActive(needsVerify);
    }

    private async void ResendEmail()
    {
        await AuthManager.Instance.ResendVerificationEmail();

        verifyEmailWarning.text = "Verification Email Sent!";
        StartCoroutine(RestoreVerifyWarningAfterDelay());
    }

    IEnumerator RestoreVerifyWarningAfterDelay()
    {
        yield return new WaitForSecondsRealtime(3);
        verifyEmailWarning.text = "Verify Email to save score to leaderboard!";
    }

    public bool getIsGameOver()
    {
        return isGameOver;
    }

    public void hideGameOverScreen()
    {
        gameOverScreen.SetActive(false);
    }

    public void showGameOverScreen()
    {
        gameOverScreen.SetActive(true);
    }
}