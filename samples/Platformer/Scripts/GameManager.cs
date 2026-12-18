// Keeps score and respawns the player when they fall off the level.
public class GameManager : Component
{
    [Tooltip("The player object, so we can respawn it.")]
    public GameObject Player;

    [Tooltip("Falling below this height (in pixels) sends the player back to the start.")]
    public float FallLimit = 900f;

    [Tooltip("Shows the coin count. It's a child of the camera, so it stays on screen.")]
    public TextRenderer ScoreText;

    [DontSerialize] public int Score { get; private set; }
    public int CoinsTotal { get; private set; }
    public bool AllCoinsCollected => Score >= CoinsTotal;

    private Vector2 _spawn;

    public override void Start()
    {
        if (Player != null) _spawn = Player.Transform.Position;
        CoinsTotal = Scene.FindObjectsOfType<Coin>().Count();
        UpdateScoreText();
        Log.Info($"Collect all {CoinsTotal} coins, then reach the flag! (A/D or arrows to move, Space to jump, R to restart)");
    }

    public void AddScore(int amount)
    {
        Score += amount;
        UpdateScoreText();
        if (AllCoinsCollected) Log.Info("All coins collected - head for the flag!");
    }

    private void UpdateScoreText()
    {
        if (ScoreText != null) ScoreText.Text = AllCoinsCollected ? $"Coins: {Score}/{CoinsTotal}  - go to the flag!" : $"Coins: {Score}/{CoinsTotal}";
    }

    public override void Update()
    {
        if (Player != null && Player.Transform.Position.Y > FallLimit) Respawn();
        if (Input.WasPressed(Keys.R)) Scene.LoadScene("Scenes/Main.scene");
    }

    public void Win()
    {
        if (ScoreText != null) ScoreText.Text = "You win! Press R to play again.";
        Log.Info("You win! Press R to play again.");
    }

    public void Respawn()
    {
        if (Player == null) return;
        Player.Transform.Position = _spawn;
        if (Player.GetComponent<Rigidbody2D>() is { } body) body.Velocity = Vector2.Zero;
        Log.Info("Ouch! Back to the start.");
    }
}
