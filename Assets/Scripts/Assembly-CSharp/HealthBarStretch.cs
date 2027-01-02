using System;
using UnityEngine;

[Serializable]
public class HealthBarStretch : MonoBehaviour
{
	public float scaledWidth;

	public float scaledHeight;

	private Rect defaultRect;

	public UnityEngine.UI.RawImage gui; // MP-FIX v3

	public virtual void Start()
	{
	}

	public virtual void Update()
	{
	}
}
