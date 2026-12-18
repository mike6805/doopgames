// Touching this sends the player back to the start.
public class Hazard : Component
{
    public override void OnCollisionEnter(Collision collision)
    {
        if (collision.GameObject.Tag == "Player")
            Scene.FindObjectOfType<GameManager>()?.Respawn();
    }

    // Gizmos are drawn in the Scene view; handy for showing invisible things.
    public override void OnDrawGizmos(Gizmos gizmos)
    {
        gizmos.Circle(Transform.Position, 40, Color.Red);
    }
}
