//login / logout / account creation

using UnityEngine;
using Firebase;
using Firebase.Auth;
using Firebase.Extensions;
using System.Threading.Tasks;

public class AuthManager : MonoBehaviour
{
    public static AuthManager Instance;

    public FirebaseAuth Auth { get; private set; }
    public FirebaseUser User => Auth?.CurrentUser;

    public bool IsSignedIn => User != null;
    public bool IsGuest => User != null && User.IsAnonymous;
    public bool IsEmailVerified => User != null && User.IsEmailVerified;
    
    private bool firebaseReady = false;
    public bool FirebaseReady => firebaseReady;

    void Awake()
    {
        // Singleton (only one survives across scenes)
        if (Instance != null)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        DontDestroyOnLoad(gameObject);

        // Initialize Firebase
        FirebaseApp.CheckAndFixDependenciesAsync().ContinueWithOnMainThread(task =>
        {
            if (task.Result == DependencyStatus.Available)
            {
                Auth = FirebaseAuth.DefaultInstance;
                firebaseReady = true;
                Debug.Log("Firebase Auth ready.");
            }
            else
            {
                Debug.LogError("Could not resolve all Firebase dependencies: " + task.Result);
                firebaseReady = false;
            }
        });
    }

    public async Task<bool> SignIn(string email, string password)
    {
        if (!firebaseReady)
        {
            Debug.LogError("Firebase not initialized yet. Try again in a moment.");
            return false;
        }

        try
        {
            await Auth.SignInWithEmailAndPasswordAsync(email, password);
            await PlayerDataManager.Instance.LoadOrCreateUser();
            await PlayerDataManager.Instance.SyncGuestScoresToAccount();
            return true;
        }
        catch (System.Exception ex)
        {
            Debug.LogError("Sign in failed: " + ex.Message);
            return false;
        }
    }

    public async Task<bool> CreateAccount(string email, string password, string username)
    {
        if (!firebaseReady)
        {
            Debug.LogError("Firebase not initialized yet. Try again in a moment.");
            return false;
        }

        try
        {
            await Auth.CreateUserWithEmailAndPasswordAsync(email, password);
            try
            {
                await User.SendEmailVerificationAsync();
            }
            catch (System.Exception ex)
            {
                // The account exists at this point; don't abandon it just because the email failed.
                // The player can use "Resend" later.
                Debug.LogWarning("Could not send verification email: " + ex.Message);
            }
            await PlayerDataManager.Instance.CreateNewUser(username, email);
            await PlayerDataManager.Instance.SyncGuestScoresToAccount();
            return true;
        }
        catch (System.Exception ex)
        {
            Debug.LogError("Account creation failed: " + ex.Message);
            return false;
        }
    }

    public async Task<bool> GuestLogin()
    {
        if (!firebaseReady)
        {
            Debug.LogError("Firebase not initialized yet. Try again in a moment.");
            return false;
        }

        try
        {
            await Auth.SignInAnonymouslyAsync();
            await PlayerDataManager.Instance.LoadOrCreateUser();
            return true;
        }
        catch (System.Exception ex)
        {
            Debug.LogError("Guest login failed: " + ex.Message);
            return false;
        }
    }

    public void SignOut()
    {
        if (Auth != null)
        {
            PlayerDataManager.Instance?.FlushPendingSave(); // while the user is still authenticated
            Auth.SignOut();
            PlayerDataManager.Instance?.ClearProfile();
        }
    }

    public async Task RefreshEmailVerified()
    {
        if (User == null || User.IsAnonymous) return;

        try
        {
            await User.ReloadAsync();
        }
        catch (System.Exception ex)
        {
            Debug.LogWarning("Could not refresh email verification status: " + ex.Message);
        }
    }

    public async Task ResendVerificationEmail()
    {
        if (User != null && !User.IsEmailVerified)
        {
            await User.SendEmailVerificationAsync();
        }
    }
}