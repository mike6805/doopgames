// The finish line. Uses a trigger collider.
public class Goal : Component
{
    [Range(0, 3)] public float CelebrationSlowMotion = 0.3f;

    private bool _won;

    public override void OnTriggerEnter(Collider2D other)
    {
        if (_won || other.GameObject.Tag != "Player") return;
        var game = Scene.FindObjectOfType<GameManager>();
        if (game != null && !game.AllCoinsCollected)
        {
            Log.Info($"Collect all the coins first! ({game.Score}/{game.CoinsTotal})");
            return;
        }
        _won = true;
        Time.TimeScale = CelebrationSlowMotion;
        Log.Info("You win! Press R to play again.");
    }

    public override void OnDestroy() => Time.TimeScale = 1f;
}
