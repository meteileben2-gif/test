using System;
using UnityEngine;

[Serializable]
public class EnemyEye : MonoBehaviour
{
	public int layerMask;

	public Transform myTransform;

	public Transform target;

	// [MP] Additional player transforms (remote co-op proxies) filled by MpGrannyDirector.
	public Transform[] extraTargets;

	public Camera cam;

	public GameObject granny;

	public float seeRange;

	public GameObject playerCrouch;

	public EnemyEye()
	{
		layerMask = 1024;
	}

	public virtual void Start()
	{
		layerMask = ~layerMask;
		if (PlayerPrefs.GetInt("DiffData") == 2)
		{
			seeRange = 250f;
		}
		else
		{
			seeRange = 200f;
		}
		cam = GetComponent<Camera>();
	}

	private float GetSeeRangeFor(bool crouch, bool hiding)
	{
		int diff = PlayerPrefs.GetInt("DiffData");
		bool hard = diff == 2 || diff == 3; // Easy/Normal/../Hard tables preserved from original
		if (crouch && hiding)
		{
			if (hard) return 400f;
			if (diff == 0) return 300f;
			return 100f;
		}
		if (crouch && !hiding)
		{
			if (hard) return 600f;
			if (diff == 0) return 500f;
			return 150f;
		}
		if (!crouch && hiding)
		{
			if (hard) return 600f;
			if (diff == 0) return 500f;
			return 150f;
		}
		if (hard) return 800f;
		if (diff == 0) return 700f;
		return 200f;
	}

	public virtual void Update()
	{
		EnemyAIGranny ai = (EnemyAIGranny)granny.GetComponent(typeof(EnemyAIGranny));
		System.Collections.Generic.List<Transform> candidates = new System.Collections.Generic.List<Transform>();
		if (target != null) candidates.Add(target);
		if (extraTargets != null)
		{
			foreach (Transform extra in extraTargets)
			{
				if (extra != null && !candidates.Contains(extra)) candidates.Add(extra);
			}
		}
		GrannyMP.NetManager mp = GrannyMP.NetManager.Instance;
		if (candidates.Count <= 1 && mp != null && mp.IsMultiplayerActive)
		{
			foreach (GrannyMP.MpPlayerInfo info in mp.Players.Values)
			{
				if (info.IsLocal || info.Model == null) continue;
				if (!candidates.Contains(info.Model.transform)) candidates.Add(info.Model.transform);
			}
		}

		Transform best = null;
		float bestDist = float.MaxValue;
		foreach (Transform cand in candidates)
		{
			bool isLocalTarget = cand == target;
			bool crouch = false;
			bool hiding = false;
			if (isLocalTarget)
			{
				playerCrawl crawl = playerCrouch != null ? (playerCrawl)playerCrouch.GetComponent(typeof(playerCrawl)) : null;
				crouch = crawl != null && crawl.PlayerHukarSig;
				hiding = ai.playerHiding;
				seeRange = GetSeeRangeFor(crouch, hiding);
			}
			else if (mp != null)
			{
				foreach (GrannyMP.MpPlayerInfo info in mp.Players.Values)
				{
					if (info.Model != null && (cand == info.Model.transform || cand.IsChildOf(info.Model.transform)))
					{
						crouch = info.Crouch;
						hiding = info.HideMode != 0;
						break;
					}
				}
			}
			float range = GetSeeRangeFor(crouch, hiding);
			Vector3 vector = cam.WorldToViewportPoint(cand.position);
			float sqrMagnitude = (cand.position - myTransform.position).sqrMagnitude;
			RaycastHit hitInfo;
			if (!Physics.Linecast(myTransform.position, cand.position, out hitInfo, layerMask))
			{
				continue;
			}
			bool nameMatch = hitInfo.collider.gameObject.name == cand.name
				|| hitInfo.collider.gameObject == cand.gameObject
				|| hitInfo.collider.transform.IsChildOf(cand)
				|| cand.IsChildOf(hitInfo.collider.transform);
			if (!nameMatch) continue;
			if (!(sqrMagnitude < range)) continue;
			if (!(vector.z > 0f && vector.x > 0f && vector.x < 1f && vector.y > 0f && vector.y < 1f)) continue;
			if (isLocalTarget && (ai.playerInPrison || ai.playerInHole)) continue;
			float dist = Mathf.Sqrt(sqrMagnitude);
			if (dist < bestDist)
			{
				bestDist = dist;
				best = cand;
			}
		}
		ai.seenTarget = best;
		ai.seePlayer = best != null;
	}
}
