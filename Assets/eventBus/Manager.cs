using UnityEngine;
using UnityEngine.UI;

public class Manager : MonoBehaviour
{
    public Button btn;

    private void Awake()
    {
        btn.onClick.AddListener(StartBtn);
    }

    public void StartBtn()
    {
        //스트링 방식 퍼블리시
        //EventBus.Publish("GameSwitchEvnet", null);

        //제너릭 타입 퍼블리시
        GameSwitchEvent a = new GameSwitchEvent();
        EventBus.Publish(a);
        
    }
}
