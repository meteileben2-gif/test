using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

namespace GrannyMP
{
    /// <summary>
    /// Replicates Granny (and the Spider) from the host to every client.
    ///
    /// Host: broadcasts GRANNY at 20 Hz (position, yaw, current animation clip
    /// + speed, and a flag bitmask mirrored from the real EnemyAIGranny).
    /// Client: its own EnemyAIGranny is disabled (see NetManager setup) and
    /// this component drives the local copy's transform + Animation instead,
    /// then mirrors the flags back onto the (disabled) script so any other
    /// client-side systems reading them (sounds, texts) see sane values.
    /// </summary>
    public class MpGrannySync : MonoBehaviour
    {
        private NetManager net;
        private EnemyAIGranny granny;
        private Animation grannyAnim;
        private Transform grannyRoot;
        private string currentClip = "";
        private float currentClipSpeed = 1f;

        private Transform spiderRoot;
        private MonoBehaviour spiderCtrl;
        private NavMeshAgent spiderAgent;
        private string spiderClip = "";

        private Vector3 grannyTargetPos;
        private float grannyTargetYaw;
        private bool hasGrannyState;
        private Vector3 spiderTargetPos;
        private float spiderTargetYaw;
        private bool hasSpiderState;

        private static readonly string[] KnownClips = new string[]
        {
            "Hit", "arrowHit", "lookBed", "Look", "Walk", "idle",
            "InnerdoorOpen", "InnerdoorLocked", "SmallDoorOpen", "Garde1Open",
            "GrannyEnd", "GrannyLooking", "GrannyPullGiljotin"
        };

        public void AttachToScene(NetManager manager)
        {
            net = manager;
            granny = FindObjectOfType<EnemyAIGranny>();
            if (granny != null)
            {
                grannyRoot = granny.transform;
                if (granny.animationHolder != null)
                    grannyAnim = granny.animationHolder.GetComponent<Animation>();
                if (grannyAnim == null && granny.animationHolder != null)
                    grannyAnim = granny.animationHolder.GetComponentInChildren<Animation>();
                grannyTargetPos = grannyRoot.position;
                grannyTargetYaw = grannyRoot.eulerAngles.y;
                hasGrannyState = true;
            }

            // Spider: find by component type name (decompiled name is spiderControll).
            spiderRoot = null;
            spiderCtrl = null;
            spiderAgent = null;
            MonoBehaviour[] all = FindObjectsOfType<MonoBehaviour>();
            foreach (MonoBehaviour mb in all)
            {
                if (mb != null && mb.GetType().Name == "spiderControll")
                {
                    spiderCtrl = mb;
                    spiderRoot = mb.transform;
                    spiderAgent = mb.GetComponent<NavMeshAgent>();
                    break;
                }
            }
            if (spiderRoot == null)
            {
                GameObject sp = GameObject.Find("Spider");
                if (sp != null) spiderRoot = sp.transform;
            }
            if (spiderRoot != null)
            {
                spiderTargetPos = spiderRoot.position;
                spiderTargetYaw = spiderRoot.eulerAngles.y;
                hasSpiderState = true;
            }
        }

        private string GetCurrentClip(Animation anim)
        {
            if (anim == null || anim.clip == null) return "idle";
            // Animation.clip is the last *played* clip; prefer a playing known clip.
            foreach (string name in KnownClips)
            {
                if (anim.GetClip(name) != null && anim.IsPlaying(name)) return name;
            }
            AnimationClip clip = anim.clip;
            return clip != null ? clip.name : "idle";
        }

        private int GetGrannyFlags()
        {
            if (granny == null) return 0;
            int f = 0;
            if (granny.seePlayer) f |= 1;
            if (granny.huntPlayer) f |= 2;
            if (granny.GrannySearching) f |= 4;
            if (granny.grannyIsFollow) f |= 8;
            if (granny.hitByArrow) f |= 16;
            if (granny.hitByGun) f |= 32;
            if (granny.bastuKilled) f |= 64;
            if (granny.hitByCar) f |= 128;
            if (granny.attackingPlayer) f |= 256;
            if (granny.playerGetCaught) f |= 512;
            if (granny.grannyLookUnderBed) f |= 1024;
            if (granny.playerHidingUnderBed) f |= 2048;
            return f;
        }

        public void HostSendGrannyState()
        {
            if (net == null || !net.IsHost || !net.IsInGameScene) return;
            if (grannyRoot == null) { AttachToScene(net); if (grannyRoot == null) return; }

            string clip = GetCurrentClip(grannyAnim);
            float clipSpeed = 1f;
            if (grannyAnim != null)
            {
                AnimationState st = grannyAnim[clip];
                if (st != null) clipSpeed = st.speed;
            }
            float vel = 0f;
            if (granny != null && granny.navComponent != null) vel = granny.navComponent.velocity.magnitude;

            string msg = MpMsg.Join("GRANNY",
                MpMsg.F(grannyRoot.position.x), MpMsg.F(grannyRoot.position.y), MpMsg.F(grannyRoot.position.z),
                MpMsg.F(grannyRoot.eulerAngles.y), clip, MpMsg.F(clipSpeed), MpMsg.F(vel),
                GetGrannyFlags().ToString());
            net.Broadcast(msg);

            if (spiderRoot != null)
            {
                string sclip = "";
                Animation sanim = spiderRoot.GetComponentInChildren<Animation>();
                if (sanim != null && sanim.clip != null) sclip = sanim.clip.name;
                string smsg = MpMsg.Join("SPIDER", spiderRoot.gameObject.activeSelf ? "1" : "0",
                    MpMsg.F(spiderRoot.position.x), MpMsg.F(spiderRoot.position.y), MpMsg.F(spiderRoot.position.z),
                    MpMsg.F(spiderRoot.eulerAngles.y), sclip);
                net.Broadcast(smsg);
            }
        }

        public void HostSendGrannyStateTo(NetConnection conn)
        {
            if (net == null || !net.IsHost || conn == null) return;
            if (grannyRoot == null) AttachToScene(net);
            if (grannyRoot == null) return;
            string clip = GetCurrentClip(grannyAnim);
            float clipSpeed = 1f;
            if (grannyAnim != null)
            {
                AnimationState st = grannyAnim[clip];
                if (st != null) clipSpeed = st.speed;
            }
            conn.SendLine(MpMsg.Join("GRANNY",
                MpMsg.F(grannyRoot.position.x), MpMsg.F(grannyRoot.position.y), MpMsg.F(grannyRoot.position.z),
                MpMsg.F(grannyRoot.eulerAngles.y), clip, MpMsg.F(clipSpeed), "0", GetGrannyFlags().ToString()));
        }

        public void ApplyActorMessage(string[] p)
        {
            if (p.Length == 0) return;
            if (p[0] == "GRANNY" && p.Length >= 9)
            {
                float x, y, z, yaw, clipSpeed, vel;
                if (!MpMsg.TryFloat(p[1], out x) || !MpMsg.TryFloat(p[2], out y) || !MpMsg.TryFloat(p[3], out z)) return;
                if (!MpMsg.TryFloat(p[4], out yaw)) yaw = 0f;
                if (!MpMsg.TryFloat(p[6], out clipSpeed)) clipSpeed = 1f;
                if (!MpMsg.TryFloat(p[7], out vel)) vel = 0f;
                int flags;
                if (!MpMsg.TryInt(p[8], out flags)) flags = 0;

                grannyTargetPos = new Vector3(x, y, z);
                grannyTargetYaw = yaw;
                hasGrannyState = true;

                // Snap if we are very wrong (join mid-game, day reset, teleports).
                if (grannyRoot != null && Vector3.Distance(grannyRoot.position, grannyTargetPos) > 6f)
                {
                    grannyRoot.position = grannyTargetPos;
                }

                if (grannyAnim != null)
                {
                    string clip = p[5];
                    if (grannyAnim.GetClip(clip) != null)
                    {
                        if (clip != currentClip || !grannyAnim.IsPlaying(clip))
                        {
                            grannyAnim.CrossFade(clip, 0.12f);
                            currentClip = clip;
                        }
                        AnimationState st = grannyAnim[clip];
                        if (st != null) st.speed = clipSpeed;
                    }
                    currentClipSpeed = clipSpeed;
                }

                if (granny != null)
                {
                    granny.seePlayer = (flags & 1) != 0;
                    granny.huntPlayer = (flags & 2) != 0;
                    granny.GrannySearching = (flags & 4) != 0;
                    granny.grannyIsFollow = (flags & 8) != 0;
                    granny.hitByArrow = (flags & 16) != 0;
                    granny.hitByGun = (flags & 32) != 0;
                    granny.bastuKilled = (flags & 64) != 0;
                    granny.hitByCar = (flags & 128) != 0;
                    granny.attackingPlayer = (flags & 256) != 0;
                    granny.playerGetCaught = (flags & 512) != 0;
                    granny.grannyLookUnderBed = (flags & 1024) != 0;
                    granny.playerHidingUnderBed = (flags & 2048) != 0;
                }
            }
            else if (p[0] == "SPIDER" && p.Length >= 7)
            {
                if (spiderRoot == null) return;
                bool active = p[1] == "1";
                if (spiderRoot.gameObject.activeSelf != active) spiderRoot.gameObject.SetActive(active);
                float x, y, z, yaw;
                if (!MpMsg.TryFloat(p[2], out x) || !MpMsg.TryFloat(p[3], out y) || !MpMsg.TryFloat(p[4], out z)) return;
                if (!MpMsg.TryFloat(p[5], out yaw)) yaw = 0f;
                spiderTargetPos = new Vector3(x, y, z);
                spiderTargetYaw = yaw;
                hasSpiderState = true;
                if (Vector3.Distance(spiderRoot.position, spiderTargetPos) > 5f) spiderRoot.position = spiderTargetPos;
            }
        }

        private void Update()
        {
            if (net == null || net.IsHost || !net.IsInGameScene) return;

            if (hasGrannyState && grannyRoot != null)
            {
                float dt = Time.deltaTime;
                float blend = 1f - Mathf.Exp(-14f * dt);
                grannyRoot.position = Vector3.Lerp(grannyRoot.position, grannyTargetPos, blend);
                // Preserve any pitch/roll the rig may have; only yaw is networked.
                float yaw = Mathf.LerpAngle(grannyRoot.eulerAngles.y, grannyTargetYaw, blend);
                Vector3 e = grannyRoot.eulerAngles;
                grannyRoot.rotation = Quaternion.Euler(e.x, yaw, e.z);
            }
            if (hasSpiderState && spiderRoot != null)
            {
                float dt = Time.deltaTime;
                float blend = 1f - Mathf.Exp(-10f * dt);
                spiderRoot.position = Vector3.Lerp(spiderRoot.position, spiderTargetPos, blend);
                float yaw = Mathf.LerpAngle(spiderRoot.eulerAngles.y, spiderTargetYaw, blend);
                spiderRoot.rotation = Quaternion.Euler(0f, yaw, 0f);
            }
        }
    }
}
