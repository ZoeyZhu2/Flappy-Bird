//save/load player data

using UnityEngine;
using Firebase.Firestore;
using Firebase.Extensions;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

[System.Serializable]
public class PlayerProfile
{
    public string username;
    public string email;

    public int normalHighScore = 0;
    public int dailyHighScore = 0;
    public string dailyHighScoreDate = "";

    public int totalRuns = 0;
    public int totalPipes = 0;

    public float musicVolume = 0.05f;
    public float soundFXVolume = 1f;
    public bool musicMuted = false;
    public bool soundFXMuted = false;
}
public class PlayerDataManager : MonoBehaviour
{
    public static PlayerDataManager Instance;

    // Created lazily: touching FirebaseFirestore.DefaultInstance before Firebase's dependency check
    // finishes can fail on Android (e.g. outdated Google Play Services).
    FirebaseFirestore db;
    FirebaseFirestore Db => db ??= FirebaseFirestore.DefaultInstance;
    string uid;

    public PlayerProfile Profile { get; private set; }

    //to track guest high scores
    private const string GUEST_HIGH_SCORE_KEY = "guest_normal_high_score";
    private const string GUEST_DAILY_HIGH_SCORE_KEY = "guest_daily_high_score";
    private const string GUEST_DAILY_DATE_KEY = "guest_daily_high_score_date";
    void Awake()
    {
        if (Instance != null)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        DontDestroyOnLoad(gameObject);
    }

    private static string Today => DateTime.UtcNow.ToString("yyyyMMdd");

    // Settings changes (slider drags, scene-load volume re-applies) are batched into one save
    // instead of writing to Firestore on every change.
    private const float SaveDelaySeconds = 1.5f;
    private bool savePending = false;

    private void ScheduleSave()
    {
        if (savePending) return;
        savePending = true;
        StartCoroutine(SaveAfterDelay());
    }

    private System.Collections.IEnumerator SaveAfterDelay()
    {
        yield return new WaitForSecondsRealtime(SaveDelaySeconds);
        FlushPendingSave();
    }

    public void FlushPendingSave()
    {
        if (!savePending) return;
        savePending = false;
        _ = SaveProfile();
    }

    void OnApplicationPause(bool paused)
    {
        if (paused) FlushPendingSave(); // mobile: app may be killed while backgrounded
    }

    void OnApplicationQuit()
    {
        FlushPendingSave();
    }

    /// <summary>Clears the in-memory profile (call on sign-out so the next user doesn't see stale data).</summary>
    public void ClearProfile()
    {
        savePending = false;
        Profile = null;
        uid = null;
    }

    /// <summary>
    /// Loads the profile if a user is signed in (e.g. Firebase restored the session on app launch)
    /// but no profile has been loaded yet.
    /// </summary>
    public async Task EnsureProfileLoaded()
    {
        if (Profile != null) return;
        if (AuthManager.Instance == null || !AuthManager.Instance.IsSignedIn) return;

        try
        {
            await LoadOrCreateUser();
            AudioManager.Instance?.ReapplyVolumeSettings();
        }
        catch (System.Exception ex)
        {
            Debug.LogError("Failed to load profile: " + ex.Message);
        }
    }

    /// <summary>Resets the daily high score if it was set on a previous (UTC) day.</summary>
    public void RolloverDailyIfNeeded()
    {
        if (Profile == null) return;

        string today = Today;
        if (Profile.dailyHighScoreDate != today)
        {
            Profile.dailyHighScore = 0;
            Profile.dailyHighScoreDate = today;
        }
    }

    /// <summary>
    /// After a guest signs in or creates an account, carry their local high scores over
    /// (keeping whichever is higher), then clear the local guest scores.
    /// </summary>
    public async Task SyncGuestScoresToAccount()
    {
        bool hasGuestData = PlayerPrefs.HasKey(GUEST_HIGH_SCORE_KEY) || PlayerPrefs.HasKey(GUEST_DAILY_HIGH_SCORE_KEY);
        if (!hasGuestData) return;
        if (Profile == null || AuthManager.Instance == null || !AuthManager.Instance.IsSignedIn || AuthManager.Instance.IsGuest) return;

        int guestNormal = PlayerPrefs.GetInt(GUEST_HIGH_SCORE_KEY, 0);
        int guestDaily = PlayerPrefs.GetInt(GUEST_DAILY_HIGH_SCORE_KEY, 0);
        string guestDailyDate = PlayerPrefs.GetString(GUEST_DAILY_DATE_KEY, "");

        RolloverDailyIfNeeded();

        bool normalImproved = guestNormal > Profile.normalHighScore;
        bool dailyImproved = guestDailyDate == Profile.dailyHighScoreDate && guestDaily > Profile.dailyHighScore;

        if (normalImproved) Profile.normalHighScore = guestNormal;
        if (dailyImproved) Profile.dailyHighScore = guestDaily;

        PlayerPrefs.DeleteKey(GUEST_HIGH_SCORE_KEY);
        PlayerPrefs.DeleteKey(GUEST_DAILY_HIGH_SCORE_KEY);
        PlayerPrefs.DeleteKey(GUEST_DAILY_DATE_KEY);
        PlayerPrefs.Save();

        if (normalImproved || dailyImproved)
        {
            await SaveProfile();
            if (normalImproved) await UpdateLeaderboardEntry(isDaily: false);
            if (dailyImproved) await UpdateLeaderboardEntry(isDaily: true);
        }
    }

    private void SaveGuestScores()
    {
        if (Profile == null) return;

        PlayerPrefs.SetInt(GUEST_HIGH_SCORE_KEY, Profile.normalHighScore);
        PlayerPrefs.SetInt(GUEST_DAILY_HIGH_SCORE_KEY, Profile.dailyHighScore);
        PlayerPrefs.SetString(GUEST_DAILY_DATE_KEY, Profile.dailyHighScoreDate);
        PlayerPrefs.Save();
    }

    // Reads a field if present; keeps the default instead of throwing when it's missing or the wrong type.
    private static T ReadField<T>(DocumentSnapshot snap, string field, T fallback)
    {
        try
        {
            return snap.TryGetValue<T>(field, out T value) && value != null ? value : fallback;
        }
        catch (System.Exception)
        {
            return fallback;
        }
    }

    public async Task CreateNewUser(string username, string email)
    {
        uid = AuthManager.Instance.User.UserId;

        Profile = new PlayerProfile
        {
            username = username,
            email = email,
            dailyHighScoreDate = Today
        };

        try
        {
            await SaveProfile();
            Debug.Log("Profile saved successfully!");
        }
        catch (System.Exception ex)
        {
            Debug.LogError("Failed to save profile: " + ex.Message);
            throw;
        }
    }

    public async Task LoadOrCreateUser()
    {
        uid = AuthManager.Instance.User.UserId;

        if (AuthManager.Instance.IsGuest)
        {
            Debug.Log("Guest user detected, loading local scores");
            Profile = new PlayerProfile();
            Profile.normalHighScore = PlayerPrefs.GetInt(GUEST_HIGH_SCORE_KEY, 0);
            Profile.dailyHighScore = PlayerPrefs.GetInt(GUEST_DAILY_HIGH_SCORE_KEY, 0);
            Profile.dailyHighScoreDate = PlayerPrefs.GetString(GUEST_DAILY_DATE_KEY, "");
            RolloverDailyIfNeeded();
            return;
        }

        DocumentReference doc = Db.Collection("users").Document(uid);
        var snap = await doc.GetSnapshotAsync();

        if (!snap.Exists)
        {
            Debug.Log("User document doesn't exist, creating new profile");
            Profile = new PlayerProfile { dailyHighScoreDate = Today };
            await SaveProfile();
        }
        else
        {
            // Read each field individually so a missing/odd field keeps its default instead of
            // discarding the whole profile (which the next save would then overwrite in Firestore).
            var defaults = new PlayerProfile();
            Profile = new PlayerProfile
            {
                username = ReadField(snap, "username", ""),
                email = ReadField(snap, "email", ""),
                normalHighScore = ReadField(snap, "normalHighScore", defaults.normalHighScore),
                dailyHighScore = ReadField(snap, "dailyHighScore", defaults.dailyHighScore),
                dailyHighScoreDate = ReadField(snap, "dailyHighScoreDate", ""),
                totalRuns = ReadField(snap, "totalRuns", defaults.totalRuns),
                totalPipes = ReadField(snap, "totalPipes", defaults.totalPipes),
                musicVolume = ReadField(snap, "musicVolume", defaults.musicVolume),
                soundFXVolume = ReadField(snap, "soundFXVolume", defaults.soundFXVolume),
                musicMuted = ReadField(snap, "musicMuted", defaults.musicMuted),
                soundFXMuted = ReadField(snap, "soundFXMuted", defaults.soundFXMuted)
            };
            RolloverDailyIfNeeded();
            Debug.Log("Profile loaded successfully");
        }
    }

    public async Task SaveProfile()
    {
        if (Profile == null) return;

        // Guests keep their data locally only; don't write anonymous users to Firestore.
        if (AuthManager.Instance != null && AuthManager.Instance.IsGuest)
        {
            SaveGuestScores();
            return;
        }

        if (string.IsNullOrEmpty(uid)) return;

        try
        {
            var data = new System.Collections.Generic.Dictionary<string, object>
            {
                { "username", Profile.username },
                { "email", Profile.email },
                { "normalHighScore", Profile.normalHighScore },
                { "dailyHighScore", Profile.dailyHighScore },
                { "dailyHighScoreDate", Profile.dailyHighScoreDate },
                { "totalRuns", Profile.totalRuns },
                { "totalPipes", Profile.totalPipes },
                { "musicVolume", Profile.musicVolume },
                { "soundFXVolume", Profile.soundFXVolume },
                { "musicMuted", Profile.musicMuted },
                { "soundFXMuted", Profile.soundFXMuted }
            };

            await Db.Collection("users").Document(uid).SetAsync(data);
            Debug.Log("Profile saved successfully!");
        }
        catch (System.Exception ex)
        {
            Debug.LogError("Failed to save profile: " + ex.Message);
        }
    }

    public void AddRun()
    {
        if (Profile == null) return;

        Profile.totalRuns++;
        _ = SaveProfile();
    }

    public void AddPipe()
    {
        if (Profile == null) return;

        Profile.totalPipes++;
        _ = SaveProfile();
    }

    // public void TryUpdateHighScore(int score, bool isDaily)
    // {
    //     if (Profile == null) return;

    //     if (isDaily)
    //     {
    //         string today = DateTime.UtcNow.ToString("yyyyMMdd");

    //         if (Profile.dailyHighScoreDate != today)
    //         {
    //             Profile.dailyHighScore = 0;
    //             Profile.dailyHighScoreDate = today;
    //         }

    //         if (score > Profile.dailyHighScore)
    //             Profile.dailyHighScore = score;
    //     }
    //     else
    //     {
    //         if (score > Profile.normalHighScore)
    //             Profile.normalHighScore = score;
    //     }
    //     _ = SaveProfile();
    // }

    public void UpdateMusicVolume(float value)
    {
        if (Profile == null) return;
        Profile.musicVolume = value;
        ScheduleSave();
    }

    public void UpdateSoundFXVolume(float value)
    {
        if (Profile == null) return;
        Profile.soundFXVolume = value;
        ScheduleSave();
    }

    public void UpdateMusicMute(bool muted)
    {
        if (Profile == null) return;
        Profile.musicMuted = muted;
        ScheduleSave();
    }

    public void UpdateSoundFXMute(bool muted)
    {
        if (Profile == null) return;
        Profile.soundFXMuted = muted;
        ScheduleSave();
    }

    // Add this to your existing PlayerDataManager class

    private async Task UpdateLeaderboardEntry(bool isDaily)
    {
        if (Profile == null)
        {
            Debug.LogError("UpdateLeaderboardEntry: Profile is null!");
            return;
        }
        
        // Don't save guest scores to leaderboard
        if (AuthManager.Instance.IsGuest)
        {
            Debug.Log("UpdateLeaderboardEntry: Skipping guest user");
            return;
        }

        // Validate uid and username
        if (string.IsNullOrEmpty(uid))
        {
            Debug.LogError("UpdateLeaderboardEntry: uid is not set!");
            return;
        }

        if (string.IsNullOrEmpty(Profile.username))
        {
            Debug.LogError("UpdateLeaderboardEntry: username is empty!");
            return;
        }

        try
        {
            long timestamp = ((DateTimeOffset)DateTime.UtcNow).ToUnixTimeSeconds();
            
            int entryScore = isDaily ? Profile.dailyHighScore : Profile.normalHighScore;

            // Firestore's Unity SDK only serializes dictionaries or [FirestoreData] classes, not anonymous types.
            var entry = new Dictionary<string, object>
            {
                { "userId", uid },
                { "username", Profile.username },
                { "score", entryScore },
                { "timestamp", timestamp }
            };

            Debug.Log($"Saving leaderboard entry: userId={uid}, username={Profile.username}, score={entryScore}, isDaily={isDaily}");

            if (isDaily)
            {
                string today = DateTime.UtcNow.ToString("yyyyMMdd");
                await Db.Collection("leaderboards").Document("daily").Collection(today).Document(uid).SetAsync(entry);
                Debug.Log($"Daily leaderboard entry saved for {today}");
            }
            else
            {
                await Db.Collection("leaderboards").Document("normal").Collection("scores").Document(uid).SetAsync(entry);
                Debug.Log("Normal leaderboard entry saved");
            }
        }
        catch (System.Exception e)
        {
            Debug.LogError($"Failed to update leaderboard: {e.Message}");
        }
    }

    public void TryUpdateHighScore(int score, bool isDaily)
    {
        if (Profile == null) return;

        bool isGuest = AuthManager.Instance != null && AuthManager.Instance.IsGuest;

        if (isDaily)
        {
            RolloverDailyIfNeeded();

            if (score > Profile.dailyHighScore)
            {
                Profile.dailyHighScore = score;
                _ = SaveProfile();
                _ = UpdateLeaderboardEntry(isDaily: true);
            }
        }
        else
        {
            if (score > Profile.normalHighScore)
            {
                Profile.normalHighScore = score;
                _ = SaveProfile();
                _ = UpdateLeaderboardEntry(isDaily: false);
            }
        }

        if (isGuest) SaveGuestScores();
    }
}
