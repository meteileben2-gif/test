using System;
using System.Collections;
using UnityEngine;

[Serializable]
public class movHead : MonoBehaviour
{
	public Texture headR;

	public Texture headL;

	public UnityEngine.UI.RawImage head; // MP-FIX v3: GUITexture removed in Unity6

	private bool headMove;

	public virtual IEnumerator Start()
	{
		SetHeadTexture(headR);
		yield return new WaitForSeconds(10f);
		SetHeadTexture(headL);
		yield return new WaitForSeconds(10f);
		SetHeadTexture(headR);
		headMove = true;
	}


	private void SetHeadTexture(Texture tex) // [MP-FIX Unity6 null-safe]
	{
		if (head == null) head = GetComponent<UnityEngine.UI.RawImage>();
		if (head != null) head.texture = tex;
	}

	public virtual void Update()
	{
		if (headMove)
		{
			headMove = false;
			StartCoroutine(moveHead());
		}
	}

	public virtual IEnumerator moveHead()
	{
		yield return new WaitForSeconds(10f);
		SetHeadTexture(headL);
		yield return new WaitForSeconds(10f);
		SetHeadTexture(headR);
		headMove = true;
	}
}
