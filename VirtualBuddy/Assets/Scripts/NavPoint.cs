using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class NavPoint : MonoBehaviour
{
    public string pointName;
    [HideInInspector] public bool followsPlayer;
    public string animTriggerName; // ����Trigger��
    public float waitAfterArrival = 0f;
    public Transform lookAtTarget;   // ��ѡ���������˭
}
