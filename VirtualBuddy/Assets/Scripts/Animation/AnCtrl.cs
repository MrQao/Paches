using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

public class AnCtrl : MonoBehaviour
{
    public Animator player;
    
    // Start is called before the first frame update
    void Start()
    {
        
    }

    // Update is called once per frame
    void Update()
    {
        
    }

    public void PlayerAn(string m_name)
    {
        var presentation = FindObjectOfType<CompanionPresentation>();
        if (presentation && presentation.PhysicalGesture(player, m_name)) return;
        if (player) player.SetTrigger(m_name);
    }
}
