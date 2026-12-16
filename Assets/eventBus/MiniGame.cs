using UnityEngine;
using UnityEngine.UI;


public class GameSwitchEvent
{
    int a = 10;
}
public class MiniGame : MonoBehaviour
{
    public bool gameFlag = false;

    public Text text;
    private void Awake()
    {
        //스트링 방식 구독
        //EventBus.Subscribe("GameSwitchEvent", GameSwitch);

        //제너릭 타입 구독
        EventBus.Subscribe<GameSwitchEvent>(GameSwitch1);
    }

    public void GameSwitch1(GameSwitchEvent a)
    {
        gameFlag = !gameFlag;
        if (gameFlag)
            text.text = "On";
        else
            text.text = "Off";
    }
    public void GameSwitch(object obj)
    {
        gameFlag = !gameFlag;
        if (gameFlag)
            text.text = "On";
        else
            text.text = "Off";
    }

    // Update is called once per frame
    void Update()
    {
        if(gameFlag)
            Debug.Log("게임중");
    }
}
