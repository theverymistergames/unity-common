using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using MisterGames.Actors;
using MisterGames.Common;
using MisterGames.Common.Jobs;
using MisterGames.Common.Maths;
using MisterGames.Common.Tick;
using MisterGames.Logic.Phys;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace MisterGames.Logic.Water {
    
    public sealed class WaterZone : MonoBehaviour, IActorComponent, IUpdate, IWaterZone {

        [Header("Volumes")]
        [SerializeField] private WaterZoneVolume[] _predefinedVolumes;
        [SerializeField] private WaterZoneVolumeCluster[] _predefinedVolumeClusters;
        
        [Header("Surface")]
        [SerializeField] private float _surfaceOffset;
        [SerializeField] [Min(0f)] private float _forceLevelDecrease = 0f;
        
        [Header("Buoyancy")]
        [SerializeField] private float _buoyancyDefault = 0f;
        [SerializeField] private float _buoyancyRandomAdd = 0.1f;
        [SerializeField] private float _buoyancyScalePositive = 1f;
        [SerializeField] private float _buoyancyScaleNegative = 1f;

        [Header("Force")]
        [SerializeField] private ForceSource _forceSource;
        [SerializeField] private float _force = 0f;
        [SerializeField] private float _deceleration = 0f;
        [SerializeField] private float _torqueDeceleration = 0f;
        
        [Header("Force Random")]
        [SerializeField] private float _randomForce = 0f;
        [SerializeField] private float _randomTorque = 0f;
        [SerializeField] private float _randomForceSpeed = 0f;
        [SerializeField] private float _randomTorqueSpeed = 0f;

        [Header("Sleep")]
        [SerializeField] [Min(0f)] private float _sleepLinearSpeed = 0.05f;
        [SerializeField] [Min(0f)] private float _sleepAngularSpeed = 0.1f;
        [SerializeField] [Min(0f)] private float _sleepDelay = 1f;
        [SerializeField] [Min(0f)] private float _wakeForceThreshold = 0.5f;

        private enum ForceSource {
            Constant,
            UseGravityMagnitude,
        }
        
        private readonly struct WaterClientData {

            public readonly bool isMainRigidbody;
            public readonly IWaterClient waterClient;
            
            public WaterClientData(bool isMainRigidbody, IWaterClient waterClient) {
                this.isMainRigidbody = isMainRigidbody;
                this.waterClient = waterClient;
            }
        }
        
        private readonly struct VolumeData {

            public readonly float3 position;
            public readonly quaternion rotation;
            public readonly quaternion inverseRotation;
            public readonly float3 size;
            public readonly float surfaceOffset;
            public readonly float forceMul;

            public VolumeData(float3 position, quaternion rotation, float3 size, float surfaceOffset, float forceMul) {
                this.position = position;
                this.rotation = rotation;
                this.inverseRotation = math.inverse(rotation);
                this.size = size;
                this.surfaceOffset = surfaceOffset;
                this.forceMul = forceMul;
            }
        }

        private readonly struct FloatingPointsPerRbData {

            public readonly int rbId;
            public readonly int firstFloatingPointIndex;
            public readonly int floatingPointCount;
            public readonly float3 centerOfMass;

            public FloatingPointsPerRbData(int rbId, int firstFloatingPointIndex, int floatingPointCount, float3 centerOfMass) {
                this.rbId = rbId;
                this.firstFloatingPointIndex = firstFloatingPointIndex;
                this.floatingPointCount = floatingPointCount;
                this.centerOfMass = centerOfMass;
            }
        }

        private readonly struct RbForceData {

            public readonly bool hasForce;
            public readonly float mul;
            public readonly float3 force;
            public readonly float3 torque;
            public readonly float3 baseForce;

            public RbForceData(bool hasForce, float mul, float3 force, float3 torque, float3 baseForce) {
                this.hasForce = hasForce;
                this.mul = mul;
                this.force = force;
                this.torque = torque;
                this.baseForce = baseForce;
            }
        }

        private readonly struct SleepData {

            public readonly float restTime;
            public readonly bool isAsleep;
            public readonly float3 force;
            public readonly float buoyancy;

            public SleepData(float restTime, bool isAsleep, float3 force, float buoyancy) {
                this.restTime = restTime;
                this.isAsleep = isAsleep;
                this.force = force;
                this.buoyancy = buoyancy;
            }
        }

        private readonly struct FloatingData {
            
            public readonly int rbId;
            public readonly int rbIndex;
            public readonly float3 point;
            public readonly float3 velocity;
            public readonly float3 angularVelocity;
            public readonly float buoyancy;
            public readonly float deceleration;
#if UNITY_EDITOR
            public readonly bool drawGizmos;
#endif
            
            public FloatingData(int rbId, int rbIndex, float3 point, float3 velocity, float3 angularVelocity, float buoyancy, float deceleration
#if UNITY_EDITOR
                , bool drawGizmos
#endif            
            ) {
                this.rbId = rbId;
                this.rbIndex = rbIndex;
                this.point = point;
                this.velocity = velocity;
                this.angularVelocity = angularVelocity;
                this.buoyancy = buoyancy;
                this.deceleration = deceleration;
#if UNITY_EDITOR
                this.drawGizmos = drawGizmos;          
#endif
            }
        }
        
        private readonly struct ForceData {
            
            public readonly int rbId;
            public readonly int rbIndex;
            public readonly float3 point;
            public readonly float3 force;
            public readonly float3 baseForce;
            public readonly float3 torque;
#if UNITY_EDITOR
            public readonly float3 surfacePoint;
            public readonly bool drawGizmos;
#endif

            public ForceData(int rbId, int rbIndex, float3 point, float3 force, float3 baseForce, float3 torque
#if UNITY_EDITOR
                , float3 surfacePoint
                , bool drawGizmos
#endif
            ) {
                this.rbId = rbId;
                this.rbIndex = rbIndex;
                this.point = point;
                this.force = force;
                this.baseForce = baseForce;
                this.torque = torque;
#if UNITY_EDITOR
                this.surfacePoint = surfacePoint;
                this.drawGizmos = drawGizmos;
#endif
            }
        }

        public event IWaterZone.TriggerCollider OnColliderEnter = delegate { };
        public event IWaterZone.TriggerCollider OnColliderExit = delegate { };

        public event IWaterZone.TriggerRigidbody OnRigidbodyEnter = delegate { };
        public event IWaterZone.TriggerRigidbody OnRigidbodyExit = delegate { };

        public HashSet<IWaterZoneVolume> Volumes { get; } = new();
        private readonly Dictionary<int, int> _volumeIdMap = new();
        
        private const float NoiseOffset = 100f;
        private const int RandomSeed = 1000;
        private const int MaxFloatingPointsToRunOnMainThread = 64;

        private readonly Dictionary<int, int> _colliderToRbIdMap = new();
        private readonly Dictionary<int, int> _rbIdToColliderCountMap = new();

        private readonly List<(int id, Rigidbody rb)> _rbList = new();
        private readonly Dictionary<int, int> _rbIdToIndexMap = new();
        private readonly Dictionary<int, WaterClientData> _rbIdToWaterClientDataMap = new();
        private readonly Dictionary<int, int> _rbIdToVolumeCountMap = new();
        private readonly Dictionary<int, SleepData> _rbIdToSleepDataMap = new();
        private readonly List<VolumeData> _lastVolumeData = new();

        private Rigidbody[] _rbByIndex = Array.Empty<Rigidbody>();
        private NativeArray<VolumeData> _volumeDataArray;
        private NativeArray<FloatingPointsPerRbData> _rbDataArray;
        private NativeArray<FloatingData> _floatingDataArray;
        private NativeArray<ForceData> _forceDataArray;
        private NativeArray<RbForceData> _rbForceArray;
        private int _floatingPointsCount;
        private bool _volumesChanged = true;
        
        private void OnEnable() {
            for (int i = 0; i < _predefinedVolumes.Length; i++) {
                AddVolume(_predefinedVolumes[i]);
            }
            
            for (int i = 0; i < _predefinedVolumeClusters.Length; i++) {
                AddVolumeCluster(_predefinedVolumeClusters[i]);
            }
        }

        private void OnDisable() {
            PlayerLoopStage.FixedUpdate.Unsubscribe(this);

            WakeUpSleepingRigidbodies();

            for (int i = 0; i < _predefinedVolumes.Length; i++) {
                RemoveVolume(_predefinedVolumes[i]);
            }

            for (int i = 0; i < _predefinedVolumeClusters.Length; i++) {
                RemoveVolumeCluster(_predefinedVolumeClusters[i]);
            }

            _lastVolumeData.Clear();
            _volumesChanged = true;
            Array.Clear(_rbByIndex, 0, _rbByIndex.Length);

            DisposeArrays();
        }

        private void DisposeArrays() {
            DisposeArray(ref _volumeDataArray);
            DisposeArray(ref _rbDataArray);
            DisposeArray(ref _floatingDataArray);
            DisposeArray(ref _forceDataArray);
            DisposeArray(ref _rbForceArray);
        }

        private static void EnsureCapacity<T>(ref NativeArray<T> array, int count) where T : struct {
            if (array.IsCreated && array.Length >= count) return;

            DisposeArray(ref array);
            array = new NativeArray<T>(math.ceilpow2(math.max(count, 1)), Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
        }

        private static void DisposeArray<T>(ref NativeArray<T> array) where T : struct {
            if (array.IsCreated) array.Dispose();
            array = default;
        }

        private void OnDestroy() {
            DisposeArrays();
            
            _rbIdToSleepDataMap.Clear();
            _rbIdToWaterClientDataMap.Clear();
            _rbIdToIndexMap.Clear();
            _rbList.Clear();
            
            Volumes.Clear();
            _volumeIdMap.Clear();
        }

        public void AddVolume(IWaterZoneVolume volume) {
            Volumes.Add(volume);
            volume.BindZone(this);
        }

        public void RemoveVolume(IWaterZoneVolume volume) {
            Volumes.Remove(volume);
            volume.UnbindZone(this);
        }

        public void AddVolumeCluster(IWaterZoneVolumeCluster cluster) {
            int id = cluster.ClusterId;
            int count = cluster.VolumeCount;

            for (int i = 0; i < count; i++) {
                _volumeIdMap[cluster.GetVolumeId(i)] = id;
            }
        }

        public void RemoveVolumeCluster(IWaterZoneVolumeCluster cluster) {
            int count = cluster.VolumeCount;
            
            for (int i = 0; i < count; i++) {
                _volumeIdMap.Remove(cluster.GetVolumeId(i));
            }
        }

        public int GetVolumeId(IWaterZoneVolume volume) {
            return _volumeIdMap.GetValueOrDefault(volume.VolumeId, volume.VolumeId);
        }

        public void TriggerEnter(Collider collider, IWaterZoneVolume volume) {
            if (collider.attachedRigidbody is not {} rb) return;
            
            int id = collider.GetHashCode();
            int rbId = rb.GetHashCode();
            
            if (!_colliderToRbIdMap.TryAdd(id, rbId)) return;

            var pos = collider.transform.position;
            volume.SampleSurface(pos, out var surfacePoint, out var surfaceNormal);
            var closestPoint = volume.GetClosestPoint(collider.transform.position);
            
            OnColliderEnter.Invoke(collider, closestPoint, surfacePoint, surfaceNormal);
            
            int oldCount = _rbIdToColliderCountMap.GetValueOrDefault(rbId);
            _rbIdToColliderCountMap[rbId] = oldCount + 1;

            if (oldCount <= 0) TriggerEnterRigidbody(rb, closestPoint, surfacePoint, surfaceNormal);
        }

        public void TriggerExit(Collider collider, IWaterZoneVolume volume) {
            if (collider is null || !_colliderToRbIdMap.Remove(collider.GetHashCode(), out int rbId)) return;

            bool isColliderAlive = collider != null;
            Vector3 closestPoint = default;
            Vector3 surfacePoint = default;
            Vector3 surfaceNormal = default;

            if (isColliderAlive) {
                var pos = collider.transform.position;
                volume.SampleSurface(pos, out surfacePoint, out surfaceNormal);
                closestPoint = volume.GetClosestPoint(pos);

                OnColliderExit.Invoke(collider, closestPoint, surfacePoint, surfaceNormal);
            }

            int newCount = _rbIdToColliderCountMap.GetValueOrDefault(rbId) - 1;
            if (newCount > 0) {
                _rbIdToColliderCountMap[rbId] = newCount;
                return;
            }

            _rbIdToColliderCountMap.Remove(rbId);
            TriggerExitRigidbody(rbId, notify: isColliderAlive, closestPoint, surfacePoint, surfaceNormal);
        }

        private void TriggerEnterRigidbody(Rigidbody rigidbody, Vector3 position, Vector3 surfacePoint, Vector3 surfaceNormal) {
            int id = rigidbody.GetHashCode();
            _rbIdToVolumeCountMap[id] = _rbIdToVolumeCountMap.GetValueOrDefault(id) + 1;
            
            if (!_rbIdToIndexMap.TryAdd(id, _rbList.Count)) return;
            
            _rbList.Add((id, rigidbody));
            
            if (rigidbody.TryGetComponent(out IWaterClient waterClient)) {
                _rbIdToWaterClientDataMap[id] = new WaterClientData(
                    isMainRigidbody: waterClient.Rigidbody == rigidbody,
                    waterClient
                );
            
                _floatingPointsCount += waterClient.FloatingPointCount;
            }
            else {
                _floatingPointsCount++;
            }
            
            OnRigidbodyEnter.Invoke(rigidbody, position, surfacePoint, surfaceNormal);
            
            PlayerLoopStage.FixedUpdate.Subscribe(this);
        }

        private void TriggerExitRigidbody(int rbId, bool notify, Vector3 position, Vector3 surfacePoint, Vector3 surfaceNormal) {
            int volumesLeft = _rbIdToVolumeCountMap[rbId] - 1;

            if (volumesLeft > 0) _rbIdToVolumeCountMap[rbId] = volumesLeft;
            else _rbIdToVolumeCountMap.Remove(rbId);
            
            if (volumesLeft > 0 || !_rbIdToIndexMap.Remove(rbId, out int index)) return;
            
            var rb = _rbList[index].rb;
            _rbList[index] = default;

            if (_rbIdToSleepDataMap.Remove(rbId, out var sleepData) && sleepData.isAsleep && rb != null) {
                rb.WakeUp();
            }

            if (_rbIdToWaterClientDataMap.Remove(rbId, out var data)) {
                _floatingPointsCount -= data.waterClient.FloatingPointCount;
            }
            else {
                _floatingPointsCount--;
            }

            if (notify) OnRigidbodyExit.Invoke(rb, position, surfacePoint, surfaceNormal);
        }

        void IUpdate.OnUpdate(float dt) {
            CreateVolumeDataArray(out int volumeCount);
            CreateFloatingData(out int rbCount, out int floatingPointsCount);

            EnsureCapacity(ref _forceDataArray, floatingPointsCount);
            EnsureCapacity(ref _rbForceArray, rbCount);

            float time = TimeSources.scaledTime;

            var calculateForceJob = new CalculateForceJob {
                floatingDataArray = _floatingDataArray,
                volumeDataArray = _volumeDataArray,
                volumeCount = volumeCount,
                forceLevel = _forceLevelDecrease,
                forceDataArray = _forceDataArray,
                torqueDeceleration = _torqueDeceleration,
                buoyancyScalePositive = _buoyancyScalePositive,
                buoyancyScaleNegative = _buoyancyScaleNegative,
                buoyancyRandom = _buoyancyRandomAdd,
                randomForce = _randomForce,
                randomForceT = time * _randomForceSpeed,
                randomTorque = _randomTorque,
                randomTorqueT = time * _randomTorqueSpeed,
            };

            var calculateRbForceJob = new CalculateRbForceJob {
                rbDataArray = _rbDataArray,
                forceDataArray = _forceDataArray,
                rbForceArray = _rbForceArray,
            };

            if (floatingPointsCount <= MaxFloatingPointsToRunOnMainThread) {
                calculateForceJob.Run(floatingPointsCount);
                calculateRbForceJob.Run(rbCount);
            }
            else {
                var calculateForceJobHandle = calculateForceJob.Schedule(floatingPointsCount, JobExt.BatchFor(floatingPointsCount));
                calculateRbForceJob.Schedule(rbCount, JobExt.BatchFor(rbCount), calculateForceJobHandle).Complete();
            }

#if UNITY_EDITOR
            var appliedArray = new NativeArray<bool>(rbCount, Allocator.Temp);
#endif

            for (int i = 0; i < rbCount; i++) {
                var rbData = _rbDataArray[i];
                if (rbData.rbId == 0) continue;

                var rb = _rbByIndex[i];
                var rbForce = _rbForceArray[i];

                if (!UpdateSleepState(rbData.rbId, rb, rbForce.baseForce, dt) || !rbForce.hasForce) continue;

                rb.AddForce(rbForce.force, ForceMode.Acceleration);
                rb.AddTorque(rbForce.torque, ForceMode.Acceleration);

#if UNITY_EDITOR
                appliedArray[i] = true;
#endif
            }

#if UNITY_EDITOR
            DrawForceGizmos(_forceDataArray, floatingPointsCount, _rbForceArray, appliedArray);
            appliedArray.Dispose();
#endif

            _volumesChanged = false;

            if (_rbList.Count == 0) PlayerLoopStage.FixedUpdate.Unsubscribe(this);
        }

#if UNITY_EDITOR
        private static void DrawForceGizmos(NativeArray<ForceData> forceDataArray, int forceDataCount, NativeArray<RbForceData> rbForceArray, NativeArray<bool> appliedArray) {
            for (int i = 0; i < forceDataCount; i++) {
                var forceData = forceDataArray[i];
                if (forceData.rbId == 0 || !forceData.drawGizmos || !appliedArray[forceData.rbIndex]) continue;

                float mul = rbForceArray[forceData.rbIndex].mul;

                DebugExt.DrawLine(forceData.point, forceData.surfacePoint, Color.white);
                DebugExt.DrawRay(forceData.point, forceData.force * mul, Color.magenta);
            }
        }
#endif

        private bool UpdateSleepState(int rbId, Rigidbody rb, float3 baseForce, float dt) {
            var sleepData = _rbIdToSleepDataMap.GetValueOrDefault(rbId);

            if (sleepData.isAsleep) {
                if (rb.IsSleeping() && math.distancesq(baseForce, sleepData.force) <= _wakeForceThreshold * _wakeForceThreshold) {
                    return false;
                }

                rb.WakeUp();
                _rbIdToSleepDataMap.Remove(rbId);
                return true;
            }

            bool isResting = rb.linearVelocity.sqrMagnitude <= _sleepLinearSpeed * _sleepLinearSpeed &&
                             rb.angularVelocity.sqrMagnitude <= _sleepAngularSpeed * _sleepAngularSpeed;

            float restTime = isResting ? sleepData.restTime + dt : 0f;

            if (restTime < _sleepDelay) {
                _rbIdToSleepDataMap[rbId] = new SleepData(restTime, isAsleep: false, default, buoyancy: 0f);
                return true;
            }

            rb.Sleep();
            _rbIdToSleepDataMap[rbId] = new SleepData(restTime, isAsleep: true, baseForce, GetBuoyancy(rbId));
            return false;
        }

        private bool CanSkipSleepingRigidbody(int rbId, Rigidbody rb) {
            return !_volumesChanged &&
                   _rbIdToSleepDataMap.TryGetValue(rbId, out var sleepData) &&
                   sleepData.isAsleep &&
                   sleepData.buoyancy.IsNearlyEqual(GetBuoyancy(rbId)) &&
                   rb.IsSleeping();
        }

        private float GetBuoyancy(int rbId) {
            return _rbIdToWaterClientDataMap.TryGetValue(rbId, out var data) && data.isMainRigidbody
                ? data.waterClient.Buoyancy
                : _buoyancyDefault;
        }

        private void WakeUpSleepingRigidbodies() {
            for (int i = 0; i < _rbList.Count; i++) {
                (int id, var rb) = _rbList[i];

                if (rb != null && _rbIdToSleepDataMap.TryGetValue(id, out var sleepData) && sleepData.isAsleep) {
                    rb.WakeUp();
                }
            }

            _rbIdToSleepDataMap.Clear();
        }

        private void CreateVolumeDataArray(out int count) {
            count = Volumes.Count;

            int index = 0;
            EnsureCapacity(ref _volumeDataArray, count);
            var volumeDataArray = _volumeDataArray;
            _volumesChanged |= count != _lastVolumeData.Count;

            foreach (var volume in Volumes) {
                volume.GetBox(out var position, out var rotation, out var size);

                var data = new VolumeData(
                    position,
                    rotation,
                    size,
                    surfaceOffset: _surfaceOffset + volume.SurfaceOffset,
                    forceMul: _force * _forceSource switch {
                        ForceSource.Constant => 1f,
                        ForceSource.UseGravityMagnitude =>
                            CustomGravity.Main.TryGetGlobalGravity(position, out var g)
                                ? g.magnitude
                                : Physics.gravity.magnitude,
                        _ => throw new ArgumentOutOfRangeException()
                    }
                );

                if (index < _lastVolumeData.Count) {
                    _volumesChanged |= !IsSameVolume(data, _lastVolumeData[index]);
                    _lastVolumeData[index] = data;
                }
                else {
                    _lastVolumeData.Add(data);
                }

                volumeDataArray[index++] = data;
            }

            if (_lastVolumeData.Count > count) _lastVolumeData.RemoveRange(count, _lastVolumeData.Count - count);
        }

        private static bool IsSameVolume(VolumeData a, VolumeData b) {
            return IsSame(a.position, b.position) &&
                   IsSame(a.rotation.value, b.rotation.value) &&
                   IsSame(a.size, b.size) &&
                   a.surfaceOffset.IsNearlyEqual(b.surfaceOffset) &&
                   a.forceMul.IsNearlyEqual(b.forceMul);
        }

        private static bool IsSame(float3 a, float3 b) {
            return a.x.IsNearlyEqual(b.x) && a.y.IsNearlyEqual(b.y) && a.z.IsNearlyEqual(b.z);
        }

        private static bool IsSame(float4 a, float4 b) {
            return a.x.IsNearlyEqual(b.x) && a.y.IsNearlyEqual(b.y) && a.z.IsNearlyEqual(b.z) && a.w.IsNearlyEqual(b.w);
        }

        private void CreateFloatingData(out int processedRbCount, out int floatingPointsCount) {
            int rbCount = _rbList.Count;

            floatingPointsCount = 0;
            int validRbCount = rbCount;
            int rbIndexer = 0;

            EnsureCapacity(ref _rbDataArray, rbCount);
            EnsureCapacity(ref _floatingDataArray, _floatingPointsCount);

            var rbDataArray = _rbDataArray;
            var floatingDataArray = _floatingDataArray;

            if (_rbByIndex.Length < rbCount) _rbByIndex = new Rigidbody[math.ceilpow2(rbCount)];
            else Array.Clear(_rbByIndex, 0, _rbByIndex.Length);

            for (int i = rbCount - 1; i >= 0; i--) {
                (int id, var rb) = _rbList[i];

                if (id != 0 && rb != null) {
                    if (rb.isKinematic || CanSkipSleepingRigidbody(id, rb)) continue;

                    int rbIndex = rbIndexer++;
                    int firstPointIndex = floatingPointsCount;
                    _rbByIndex[rbIndex] = rb;

                    float3 velocity = rb.linearVelocity;
                    float3 angularVelocity = rb.angularVelocity;
                    float3 centerOfMass = rb.worldCenterOfMass;
                    
                    if (_rbIdToWaterClientDataMap.TryGetValue(id, out var data) && data.isMainRigidbody) {
                        if (data.waterClient.IgnoreWaterZone) {
                            rbDataArray[rbIndex] = default;
                            continue;
                        }

                        int fpCount = data.waterClient.FloatingPointCount;
                        float buoyancy = data.waterClient.Buoyancy;
                        float decelerationMul = data.waterClient.DecelerationMul * _deceleration;
                        
                        for (int j = 0; j < fpCount; j++) {
                            floatingDataArray[floatingPointsCount++] = new FloatingData(
                                id,
                                rbIndex,
                                data.waterClient.GetFloatingPoint(j),
                                velocity,
                                angularVelocity,
                                buoyancy,
                                decelerationMul
#if UNITY_EDITOR
                                , data.waterClient.DrawGizmos
#endif
                            );
                        }
                        
                        rbDataArray[rbIndex] = new FloatingPointsPerRbData(id, firstPointIndex, fpCount, centerOfMass);
                        continue;
                    }
                    
                    floatingDataArray[floatingPointsCount++] = new FloatingData(
                        id,
                        rbIndex,
                        rb.position,
                        velocity,
                        angularVelocity,
                        _buoyancyDefault,
                        _deceleration
#if UNITY_EDITOR
                        , _showNoClientGizmo
#endif
                    );
                    
                    rbDataArray[rbIndex] = new FloatingPointsPerRbData(id, firstPointIndex, 1, centerOfMass);
                    continue;
                }

                if (_rbIdToIndexMap.Remove(id)) {
                    _rbIdToSleepDataMap.Remove(id);

                    if (_rbIdToWaterClientDataMap.Remove(id, out var data)) {
                        _floatingPointsCount -= data.waterClient.FloatingPointCount;
                    }
                    else {
                        _floatingPointsCount--;
                    }
                }
                
                if (_rbList[--validRbCount] is var swap && swap.rb != null) 
                {
                    _rbList[i] = swap;
                    _rbIdToIndexMap[swap.id] = i;
                }
            }

            _rbList.RemoveRange(validRbCount, rbCount - validRbCount);
            processedRbCount = rbIndexer;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static float3 GetNoiseVector(float2 t, float offset) {
            return new float3(
                noise.cnoise(t + offset),
                noise.cnoise(t + 7f * offset),
                noise.cnoise(t + 11f * offset)
            );
        }
        
        [BurstCompile]
        private struct CalculateForceJob : IJobParallelFor {
            
            [ReadOnly] public NativeArray<FloatingData> floatingDataArray;
            [ReadOnly] public NativeArray<VolumeData> volumeDataArray;
            [ReadOnly] public int volumeCount;
            [ReadOnly] public float forceLevel;
            [ReadOnly] public float torqueDeceleration;

            [ReadOnly] public float buoyancyScalePositive;
            [ReadOnly] public float buoyancyScaleNegative;
            [ReadOnly] public float buoyancyRandom;
            
            [ReadOnly] public float randomForceT;
            [ReadOnly] public float randomForce;
            [ReadOnly] public float randomTorqueT;
            [ReadOnly] public float randomTorque;
            
            [WriteOnly] public NativeArray<ForceData> forceDataArray;
            
            public void Execute(int index) {
                var floatingData = floatingDataArray[index];
                var point = floatingData.point;
                float3 force = default;
                
                var up = new float3(0f, 1f, 0f);
                int validProxyCount = 0;

#if UNITY_EDITOR
                float3 surfacePoint = default;
#endif
                
                for (int i = 0; i < volumeCount; i++) {
                    var volumeData = volumeDataArray[i];

                    var localPoint = math.mul(volumeData.inverseRotation, point - volumeData.position);
                    var halfSize = volumeData.size * 0.5f;

                    if (localPoint.x < -halfSize.x || localPoint.x > halfSize.x ||
                        localPoint.y < -halfSize.y || localPoint.y > halfSize.y ||
                        localPoint.z < -halfSize.z || localPoint.z > halfSize.z) 
                    {
                        continue;
                    }
                    
                    var sn = math.mul(volumeData.rotation, up);
                    var sc = volumeData.position + sn * (halfSize.y + volumeData.surfaceOffset);
                    var sp = point + math.project(sc - point, sn);
                    
#if UNITY_EDITOR
                    surfacePoint += sp;
#endif
                    
                    // Point is above the surface
                    if (math.dot(sp - point, sn) <= 0f) continue;
                    
                    validProxyCount++;
                    
                    float forceMul = forceLevel > 0f ? math.clamp(math.distance(sp, point) / forceLevel, 0f, 1f) : 1f;
                    force += volumeData.forceMul * forceMul * sn;
                }

                if (validProxyCount <= 0) {
                    forceDataArray[index] = default;
                    return;
                }

                float randomSeed = floatingData.rbId % RandomSeed;

                float buoyancy = floatingData.buoyancy;
                
                if (buoyancy > 0f) {
                    buoyancy = buoyancyScalePositive * math.max(0f, buoyancy + noise.cnoise((float2) randomSeed) * buoyancyRandom);
                }
                else {
                    buoyancy = buoyancyScaleNegative * math.min(0f, buoyancy + noise.cnoise((float2) randomSeed) * buoyancyRandom);
                }
                
                var baseForce = (1f + buoyancy) * force / validProxyCount;

                force = baseForce
                        - floatingData.deceleration * floatingData.velocity
                        + GetNoiseVector(randomForceT, NoiseOffset * randomSeed) * randomForce;

                var torque = -floatingData.deceleration * floatingData.angularVelocity * torqueDeceleration 
                             + GetNoiseVector(randomTorqueT, NoiseOffset * 5f * randomSeed) * randomTorque;
                
                forceDataArray[index] = new ForceData(
                    floatingData.rbId,
                    floatingData.rbIndex,
                    floatingData.point,
                    force,
                    baseForce,
                    torque
#if UNITY_EDITOR
                    , surfacePoint / validProxyCount
                    , floatingData.drawGizmos
#endif
                );
            }
        }
        
        [BurstCompile]
        private struct CalculateRbForceJob : IJobParallelFor {

            [ReadOnly] public NativeArray<FloatingPointsPerRbData> rbDataArray;
            [ReadOnly] public NativeArray<ForceData> forceDataArray;

            [WriteOnly] public NativeArray<RbForceData> rbForceArray;

            public void Execute(int index) {
                var data = rbDataArray[index];
                int validFloatingPointsCount = 0;
                float3 baseForce = default;
                float3 force = default;
                float3 torque = default;

                for (int i = 0; i < data.floatingPointCount; i++) {
                    var forceData = forceDataArray[i + data.firstFloatingPointIndex];
                    if (forceData.rbId == 0) continue;

                    validFloatingPointsCount++;
                    baseForce += forceData.baseForce;
                    force += forceData.force;
                    torque += forceData.torque + math.cross(forceData.point - data.centerOfMass, forceData.force);
                }

                float mul = validFloatingPointsCount > 0 ? 1f / validFloatingPointsCount : 0f;

                rbForceArray[index] = new RbForceData(
                    hasForce: validFloatingPointsCount > 0,
                    mul,
                    mul * force,
                    mul * torque,
                    mul * baseForce
                );
            }
        }
        
#if UNITY_EDITOR
        [Header("Debug")]
        [SerializeField] private bool _showNoClientGizmo;
#endif
    }
    
}