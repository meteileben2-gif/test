using System;
using UnityEngine;

[Serializable]
public class CountKeys : MonoBehaviour
{
	public int keys;

	public GameObject keyCounterParent;

	public virtual void Start()
	{
	}

	public virtual void Update()
	{
		keyCounterParent.GetComponent<UnityEngine.UI.Text>().text = keys.ToString();
	}

	public virtual void countUpkeys()
	{
		keys++;
	}

	public virtual void countDownkeys()
	{
		keys--;
	}
}
