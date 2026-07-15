using UnityEngine;

[CreateAssetMenu(menuName = "Rhythm Game/Obstacle Prefab Set")]
public class ObstaclePrefabSet : ScriptableObject
{
    public GameObject obstacleA;
    public GameObject obstacleB;
    public GameObject obstacleUp;
    public GameObject obstacleDown;
    public GameObject obstacleAB;

    public GameObject obstacleAUp;
    public GameObject obstacleADown;
    public GameObject obstacleBUp;
    public GameObject obstacleBDown;

    public GameObject GetPrefab(string type)
    {
        switch (type)
        {
            case "A":
                return obstacleA;

            case "B":
                return obstacleB;

            case "UP":
                return obstacleUp;

            case "DOWN":
                return obstacleDown;

            case "A_B":
                return obstacleAB;

            case "A_UP":
                return obstacleAUp;

            case "A_DOWN":
                return obstacleADown;

            case "B_UP":
                return obstacleBUp;

            case "B_DOWN":
                return obstacleBDown;

            default:
                Debug.LogWarning("Unknown obstacle type: " + type);
                return obstacleA;
        }
    }
}
