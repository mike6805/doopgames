// A collectible. It needs a collider with "Is Trigger" ticked, so the player passes through it.
public class Coin : Component
{
    public int Value = 1;

    public override void OnTriggerEnter(Collider2D other)
    {
        if (other.GameObject.Tag != "Player") return;
        Scene.FindObjectOfType<GameManager>()?.AddScore(Value);
        GameObject.Destroy();
    }
}
