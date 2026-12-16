using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.InputSystem;
using UnityEngine.ResourceManagement.AsyncOperations;

public class SoundManager : MonoBehaviour
{
    public List<AudioClip> wavList;

    public string key = "Assets/00.Scripts/Sound";

    private async void Awake()
    {
        //AsyncOperationHandle<AudioClip> handle = default;

        Addressables.LoadAssetsAsync<AudioClip>(
            "Wav",
            null
        ).Completed += handle =>
        {
            if (handle.Status == AsyncOperationStatus.Succeeded)
            {
                wavList = new List<AudioClip>(handle.Result);

                Debug.Log($"WAV 전체 로드 완료: {wavList.Count}개");

                foreach (AudioClip clip in wavList)
                {
                    Debug.Log(clip.name);
                }
            }
        };
    }
}
