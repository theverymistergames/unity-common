using System;
using System.Collections.Generic;
using MisterGames.Actors;
using MisterGames.Common;
using MisterGames.Common.Maths;
using MisterGames.Common.Tick;
using MisterGames.Input.Actions;
using UnityEngine;
using UnityEngine.Serialization;

namespace MisterGames.Character.Transport {
    
    public sealed class CarController : MonoBehaviour, IActorComponent, IUpdate {

        [Header("Inputs")]
        [SerializeField] private InputActionRef _move;
        [SerializeField] private InputActionRef _brake;
        [SerializeField] private InputActionRef[] _nitro;
        [FormerlySerializedAs("_gasGamepad")]
        [SerializeField] private InputActionRef _gas;
        [FormerlySerializedAs("_brakeGamepad")]
        [FormerlySerializedAs("_reverseGamepad")]
        [SerializeField] private InputActionRef _reverse;
        [SerializeField] private Vector2 _inputSmoothing = new(10f, 10f);
        [SerializeField] private Vector2 _inputSmoothingRelease = new(10f, 10f);

        [Header("Startup")]
        [SerializeField] private IgnitionMode _ignitionMode;
        [SerializeField] [Min(0f)] private float _ignitionDelayAfterEnter = 0.15f;
        [SerializeField] [Min(0f)] private float _ignitionDuration = 0.6f;
        
        [Header("Mass")]
        [SerializeField] private float _mass = 100f;
        [SerializeField] private Vector3 _centerOfMass;
        [SerializeField] private Vector3 _centerOfMassAir;
        [SerializeField] private float _forcesScale = 1f;
        
        [Header("Acceleration")]
        [SerializeField] private DriveMode _driveMode;
        [SerializeField] [Min(0f)] private float _maxSpeed = 10f;
        [SerializeField] [Min(0f)] private float _acceleration = 30f;
        [SerializeField] [Min(0f)] private float _inputThreshold = 0.1f;
        [SerializeField] [Min(0f)] private float _speedToRpm = 0.1f;
        [SerializeField] [Min(0f)] private float _rpmMin = 0.6f;
        [SerializeField] [Min(0f)] private float _rpmMax = 6f;
        [SerializeField] [Min(0f)] private float _rpmUpSmoothing = 8f;
        [SerializeField] [Min(0f)] private float _rpmUpNotGroundedSmoothing = 3f;
        [SerializeField] [Min(0f)] private float _rpmDownSmoothing = 0.7f;
        
        [Header("Nitro")]
        [SerializeField] [Min(0f)] private float _maxSpeedNitro = 5f;
        [SerializeField] [Min(0f)] private float _nitroAcceleration = 30f;
        [SerializeField] [Min(0f)] private float _nitroProgressSmoothing = 7f;
        
        [Header("Brakes")]
        [SerializeField] private DriveMode _brakeMode;
        [SerializeField] private DriveMode _driftMode;
        [SerializeField] [Min(0f)] private float _brakeAcceleration = 50f;
        [SerializeField] [Min(0f)] private float _brakeSideExtremumSlip = 0.4f;
        [SerializeField] [Min(0f)] private float _brakeForwardExtremumSlip = 0.4f;
        [SerializeField] [Min(0f)] private float _brakeSmoothing = 15f;
        [SerializeField] [Min(0f)] private float _slipSmoothing = 15f;
        
        [Header("Steering")]
        [SerializeField] [Range(0f, 180f)] private float _steerMaxAngle = 45f;
        [SerializeField] [Min(0f)] private float _steerSmoothing = 1f;
        
        [Header("Stability")]
        [SerializeField] [Min(0f)] private float _idleBrakeTorque = 100f;
        [SerializeField] [Min(0f)] private float _idleBrakeMaxSpeed = 1f;
        [SerializeField] [Min(0f)] private float _lateralGrip = 2f;
        [SerializeField] [Min(0f)] private float _substepsSpeedThreshold = 5f;
        [SerializeField] [Min(1)] private int _substepsBelowThreshold = 12;
        [SerializeField] [Min(1)] private int _substepsAboveThreshold = 15;
        
        [Header("Overturn")]
        [SerializeField] private float _overturnForce;
        [SerializeField] [Range(0f, 180f)] private float _overturnAngleMin = 80f;
        [SerializeField] [Min(0f)] private float _minTimeOverturnedToApplyForce = 0.5f;
        
        [Header("Air Stability")]
        [SerializeField] private Vector3 _airAlignForce = new(10f, 0f, 10f);
        [SerializeField] private Vector3 _airAngularDamping = new(2f, 2f, 2f);
        
        [Header("Wheels")]
        [SerializeField] private Vector3 _sideOffset;
        [SerializeField] [Min(0f)] private float _wheelMass = 10f;
        [SerializeField] [Min(0f)] private float _wheelSpring = 2000f;
        [SerializeField] [Min(0f)] private float _wheelDamper = 100f;
        [SerializeField] private WheelData[] _wheels;

        [Header("Debug")]
        [SerializeField] private bool _showDebugInfo;
         
        private enum DriveMode {
            Forward,
            Rear,
            Full
        }
        
        private enum Axel {
            Front,
            Rear,
        }

        private enum IgnitionMode {
            OnAcceleration,
            OnEnter,
        }

        [Serializable]
        private struct WheelData {
            public Axel axel;
            public Transform geo;
            public WheelCollider collider;
            [NonSerialized] public float forwardExtremumSlip;
            [NonSerialized] public float sideExtremumSlip;
        }

        public event Action OnEnter = delegate { };
        public event Action OnExit = delegate { };
        
        /// <summary>
        /// With ignition duration as a parameter. 
        /// </summary>
        public event Action<float> OnStartIgnition = delegate { };
        
        /// <summary>
        /// With boolean 'is ignition active' as a parameter.
        /// </summary>
        public event Action<bool> OnIgnition = delegate { };
        
        /// <summary>
        /// With boolean 'is brake active' as a parameter.
        /// </summary>
        public event Action<bool> OnBrake = delegate { };

        public Transform Root { get; private set; }
        public bool IsBrakeOn { get; private set; }
        public bool IsIgnitionOn { get; private set; }
        public bool IsEntered { get; private set; }
        public float Speed { get; private set; }
        public float ForwardSpeed { get; private set; }
        public bool IsGrounded { get; private set; }
        public float Rpm { get; private set; }
        public float BrakeForce { get; private set; }
        public bool AreBrakeWheelsGrounded { get; private set; }
        public bool AreDriveWheelsGrounded { get; private set; }
        public bool IsNitroActive { get; private set; }
        public float NitroActivation { get; private set; }
        public float GasInput { get; private set; }
        public float ReverseInput { get; private set; }
        public float BrakeInput { get; private set; }

        private readonly Dictionary<WheelCollider, int> _wheelIndexMap = new();
        private IActor _actor;
        private Rigidbody _rigidbody;
        private Vector2 _input;
        private float _lastTimeNotOverturned;
        private float _ignitionStartTime;
        private float _enterTime;
        private bool _isIgnitionStartRequested;

        public bool IsWheelBrakeActive(WheelCollider wheelCollider) {
            return IsBrakeOn && 
                   _wheelIndexMap.TryGetValue(wheelCollider, out int i) && 
                   i >= 0 && i < _wheels.Length && 
                   IsMatch(_wheels[i].axel, _brakeMode);
        }
        
        void IActorComponent.OnAwake(IActor actor) {
            _rigidbody = actor.GetComponent<Rigidbody>();
            Root = _rigidbody.transform;
            
            InitializeMass();
            InitializeWheels();
            SetupWheelsData();
            ResetWheelForces();
            AnimateWheels();

            PlayerLoopStage.FixedUpdate.Subscribe(this);
        }

        void IActorComponent.OnDestroyed(IActor actor) {
            PlayerLoopStage.FixedUpdate.Unsubscribe(this);
        }

        private void OnEnable() {
            _enterTime = TimeSources.scaledTime;
            IsEntered = true;
            OnEnter.Invoke();
        }

        private void OnDisable() {
            EnableIgnition(false);
            EnableBrakes(false);
            
            IsEntered = false;
            OnExit.Invoke();
            
            ResetWheelForces();
            AnimateWheels();
            
            GasInput = 0f;
            ReverseInput = 0f;
            BrakeInput = 0f;
        }

        private void InitializeMass() {
            _rigidbody.mass = _mass;
        }
        
        private void InitializeWheels() {
            _wheelIndexMap.Clear();
            
            for (int i = 0; i < _wheels.Length; i++) {
                ref var wheel = ref _wheels[i];
                
                var forwardFriction = wheel.collider.forwardFriction;
                var sidewaysFriction = wheel.collider.sidewaysFriction;
                
                wheel.forwardExtremumSlip = forwardFriction.extremumSlip;
                wheel.sideExtremumSlip = sidewaysFriction.extremumSlip;
                
                // Workaround for Unity 6 wheels bug
                wheel.collider.enabled = false;
                wheel.collider.enabled = true;
                
                _wheelIndexMap[wheel.collider] = i;
            }

            if (_wheels.Length > 0) {
                _wheels[0].collider.ConfigureVehicleSubsteps(_substepsSpeedThreshold, _substepsBelowThreshold, _substepsAboveThreshold);
            }
        }

        private void SetupWheelsData() {
            for (int i = 0; i < _wheels.Length; i++) {
                ref var wheel = ref _wheels[i];
                var sus = wheel.collider.suspensionSpring;
                sus.spring = _wheelSpring;
                sus.damper = _wheelDamper;
                wheel.collider.suspensionSpring = sus;
                wheel.collider.mass = _wheelMass;
            }
        }

        private bool IsNitroPressed() {
            for (int i = 0; i < _nitro.Length; i++) {
                if (_nitro[i].Get().IsPressed()) return true;
            }
            return false;
        }

        void IUpdate.OnUpdate(float dt) {
            AnimateWheels();

            if (!IsEntered) return;

            ReadPedalsInput();
            EnableBrakes(!IsIgnitionOn || BrakeInput > 0f);
            CheckIgnition();
            
            var targetInput = new Vector2(_move.Get().ReadValue<Vector2>().x, ReadThrottleInput());

            var smoothing = new Vector2(
                targetInput.x.IsNearlyZero() ? _inputSmoothingRelease.x : _inputSmoothing.x,
                targetInput.y.IsNearlyZero() ? _inputSmoothingRelease.y : _inputSmoothing.y
            );
            
            _input.x = Mathf.Lerp(_input.x, targetInput.x, dt * smoothing.x);
            _input.y = Mathf.Lerp(_input.y, targetInput.y, dt * smoothing.y);
            
            float brake = BrakeInput;
            bool idleBrake = Mathf.Abs(targetInput.y) < _inputThreshold && brake.IsNearlyZero() && Speed < _idleBrakeMaxSpeed;
            bool nitro = IsIgnitionOn && _input.y >= _inputThreshold && IsNitroPressed();

            IsNitroActive = nitro;
            NitroActivation = NitroActivation.SmoothExpNonZero(nitro ? 1f : 0f, _nitroProgressSmoothing, dt);
            
            float acceleration = Mathf.Lerp(_acceleration, _nitroAcceleration, NitroActivation);
            float brakeForce = 0f;
            bool atLeastOneDriveWheelGrounded = false;
            bool atLeastOneBrakeWheelGrounded = false;
            bool atLeastOneWheelGrounded = false;
            
            for (int i = 0; i < _wheels.Length; i++) {
                ref var wheel = ref _wheels[i];
                bool isGrounded = wheel.collider.isGrounded;
                
                Steer(ref wheel, _input.x, dt);
                Accelerate(ref wheel, _input.y, acceleration, dt);
                Brake(ref wheel, brake, dt);
                
                brakeForce += wheel.collider.brakeTorque;
                
                if (idleBrake && isGrounded) {
                    wheel.collider.brakeTorque = Mathf.Max(wheel.collider.brakeTorque, _idleBrakeTorque);
                }
                
                atLeastOneWheelGrounded |= isGrounded;
                if (IsMatch(wheel.axel, _driveMode)) atLeastOneDriveWheelGrounded |= isGrounded;
                if (IsMatch(wheel.axel, _brakeMode)) atLeastOneBrakeWheelGrounded |= isGrounded;
            }

            if (atLeastOneWheelGrounded) ApplyLateralGrip(brake);
            
            var massCenter = atLeastOneWheelGrounded ? _centerOfMass : _centerOfMassAir; 
            _rigidbody.centerOfMass = Vector3.Scale(massCenter, Root.localScale);
            
            var vel = _rigidbody.linearVelocity;
            float maxSpeed = nitro ? _maxSpeedNitro : _maxSpeed;
            _rigidbody.linearVelocity = VectorUtils.ClampVelocity(vel, Vector3.ProjectOnPlane(vel, Vector3.up), maxSpeed);

            AreBrakeWheelsGrounded = atLeastOneBrakeWheelGrounded;
            AreDriveWheelsGrounded = atLeastOneDriveWheelGrounded;
            IsGrounded = atLeastOneWheelGrounded;
            
            Speed = _rigidbody.linearVelocity.magnitude;
            ForwardSpeed = Vector3.Dot(_rigidbody.linearVelocity, Root.forward);
            BrakeForce = _wheels.Length > 0 ? brakeForce / _wheels.Length : 0f;
            
            ApplyAntiOverturn(_input.x);
            ApplyAirStability();
            UpdateRpm(dt);
        }

        private void CheckIgnition() {
            if (IsIgnitionOn || TimeSources.scaledTime < _enterTime + _ignitionDelayAfterEnter) return;

            switch (_ignitionMode) {
                case IgnitionMode.OnEnter:
                    StartIgnition(_ignitionDuration);
                    break;
                
                case IgnitionMode.OnAcceleration:
                    if (ReadThrottleInput().IsNearlyZero()) EnableIgnition(false, forceNotify: _isIgnitionStartRequested);
                    else StartIgnition(_ignitionDuration);
                    break;
            }

            if (!_isIgnitionStartRequested || TimeSources.scaledTime < _ignitionStartTime + _ignitionDuration) return;

            EnableIgnition(true);
        }

        private void UpdateRpm(float dt) {
            bool accelerationPressed = !ReadThrottleInput().IsNearlyZero();
            
            float targetRpm = accelerationPressed
                ? AreDriveWheelsGrounded 
                    ? Mathf.Clamp(_rpmMin + _rigidbody.linearVelocity.magnitude * _speedToRpm, 0f, _rpmMax) 
                    : _rpmMax
                : _rpmMin;

            float f = accelerationPressed
                ? AreDriveWheelsGrounded ? _rpmUpSmoothing : _rpmUpNotGroundedSmoothing
                : _rpmDownSmoothing;
            
            Rpm = Mathf.Lerp(Rpm, targetRpm, f * dt);
        }

        private void ReadPedalsInput() {
            GasInput = _gas.Get()?.ReadValue<float>() ?? 0f;
            ReverseInput = _reverse.Get()?.ReadValue<float>() ?? 0f;
            BrakeInput = _brake.Get().ReadValue<float>();
        }

        private float ReadThrottleInput() {
            return GasInput - ReverseInput;
        }

        private void StartIgnition(float duration) {
            if (_isIgnitionStartRequested) return;

            _ignitionStartTime = TimeSources.scaledTime;
            _isIgnitionStartRequested = true;
            
            OnStartIgnition.Invoke(duration);
        }
        
        private void EnableBrakes(bool enabled) {
            bool notify = enabled != IsBrakeOn;
            IsBrakeOn = enabled;

            if (notify) OnBrake.Invoke(IsBrakeOn);
        }

        private void EnableIgnition(bool enabled, bool forceNotify = false) {
            bool notify = enabled != IsIgnitionOn;
            
            IsIgnitionOn = enabled;
            _isIgnitionStartRequested = false;

            if (forceNotify || notify) OnIgnition.Invoke(IsIgnitionOn);
        }

        private void ResetWheelForces() {
            for (int i = 0; i < _wheels.Length; i++) {
                ref var wheel = ref _wheels[i];

                wheel.collider.motorTorque = 0f;
                wheel.collider.brakeTorque = _idleBrakeTorque;
                wheel.collider.steerAngle = 0f;

                var forwardFriction = wheel.collider.forwardFriction;
                var sidewaysFriction = wheel.collider.sidewaysFriction;

                forwardFriction.extremumSlip = wheel.forwardExtremumSlip;
                sidewaysFriction.extremumSlip = wheel.sideExtremumSlip;

                wheel.collider.forwardFriction = forwardFriction;
                wheel.collider.sidewaysFriction = sidewaysFriction;
            }
        }
        
        private void Steer(ref WheelData wheel, float input, float dt) {
            if (wheel.axel == Axel.Rear) return;

            wheel.collider.steerAngle = Mathf.Lerp(wheel.collider.steerAngle, input * _steerMaxAngle, _steerSmoothing * dt);
        }

        private void Accelerate(ref WheelData wheel, float input, float acceleration, float dt) {
            if (!IsIgnitionOn || !IsMatch(wheel.axel, _driveMode)) return;
            
            input = Mathf.Abs(input) < _inputThreshold ? 0f : input;
            
            wheel.collider.motorTorque = input * acceleration * _forcesScale * dt;
        }

        private void Brake(ref WheelData wheel, float brakeInput, float dt) {
            if (IsMatch(wheel.axel, _brakeMode)) {
                float brake = brakeInput * _brakeAcceleration * _forcesScale * dt;
                wheel.collider.brakeTorque = !brakeInput.IsNearlyZero()
                    ? wheel.collider.brakeTorque.SmoothExpNonZero( brake, _brakeSmoothing, dt)
                    : brake;
            }
            else {
                wheel.collider.brakeTorque = 0f;
            }
            
            var forwardFriction = wheel.collider.forwardFriction;
            var sidewaysFriction = wheel.collider.sidewaysFriction;
            
            if (IsMatch(wheel.axel, _driftMode)) {
                forwardFriction.extremumSlip = brakeInput.IsNearlyZero()
                    ? forwardFriction.extremumSlip.SmoothExpNonZero( wheel.forwardExtremumSlip, _slipSmoothing, dt)
                    : Mathf.Lerp(wheel.forwardExtremumSlip, _brakeForwardExtremumSlip, brakeInput);
                
                sidewaysFriction.extremumSlip = brakeInput.IsNearlyZero()
                    ? sidewaysFriction.extremumSlip.SmoothExpNonZero( wheel.sideExtremumSlip, _slipSmoothing, dt)
                    : Mathf.Lerp(wheel.sideExtremumSlip, _brakeSideExtremumSlip, brakeInput);
            }
            else {
                forwardFriction.extremumSlip = wheel.forwardExtremumSlip;
                sidewaysFriction.extremumSlip = wheel.sideExtremumSlip;
            }
            
            wheel.collider.forwardFriction = forwardFriction;
            wheel.collider.sidewaysFriction = sidewaysFriction;   
        }
        
        private static bool IsMatch(Axel axel, DriveMode mode) {
            return axel == Axel.Front && mode != DriveMode.Rear ||
                   axel == Axel.Rear && mode != DriveMode.Forward;
        }

        private void ApplyLateralGrip(float brake) {
            if (_lateralGrip <= 0f) return;
            
            var right = Root.right;
            float lateralSpeed = Vector3.Dot(_rigidbody.linearVelocity, right);
            
            _rigidbody.AddForce(-lateralSpeed * _lateralGrip * (1f - Mathf.Clamp01(brake)) * right, ForceMode.Acceleration);
        }

        private void ApplyAntiOverturn(float input) {
            var up = Root.up;
            
            if (Vector3.Angle(up, Vector3.up) < _overturnAngleMin) {
                _lastTimeNotOverturned = TimeSources.scaledTime;
                return;
            }

            if (TimeSources.scaledTime < _lastTimeNotOverturned + _minTimeOverturnedToApplyForce) {
                return;
            }

            _rigidbody.AddRelativeTorque(_overturnForce * input * Vector3.forward, ForceMode.Acceleration);
        }

        private void ApplyAirStability() {
            if (IsGrounded) return;

            var alignAxis = Root.InverseTransformDirection(Vector3.Cross(Root.up, Vector3.up));
            var angularVelocity = Root.InverseTransformDirection(_rigidbody.angularVelocity);
            
            var torque = Vector3.Scale(alignAxis, _airAlignForce) - Vector3.Scale(angularVelocity, _airAngularDamping);
            _rigidbody.AddRelativeTorque(torque, ForceMode.Acceleration);
        }

        private void AnimateWheels() {
            var rootPos = _rigidbody.position;
            var right = _rigidbody.rotation * Vector3.right;
            
            for (int i = 0; i < _wheels.Length; i++) {
                ref var wheel = ref _wheels[i];
                
                wheel.collider.GetWorldPose(out var pos, out var rot);

                float side = Mathf.Sign(Vector3.Dot(pos - rootPos, right));
                var offset = _sideOffset.WithX(_sideOffset.x * side);
                
                wheel.geo.SetPositionAndRotation(pos + rot * offset, rot);
            }
        }
        
#if UNITY_EDITOR
        private void OnValidate() {
            if (_rigidbody == null) return;
            
            InitializeMass();
            SetupWheelsData();
        }

        private void OnDrawGizmos() {
            if (!_showDebugInfo || _rigidbody == null) return;

            DebugExt.DrawSphere(_rigidbody.position, 0.05f, Color.green, gizmo: true);
            DebugExt.DrawSphere(_rigidbody.position + _rigidbody.centerOfMass, 0.03f, Color.cyan, gizmo: true);

            if (!Application.isPlaying) return;
            
            UnityEditor.Handles.Label(_rigidbody.position + Vector3.up, $"Ignition {(IsIgnitionOn ? "ON" : "OFF")}\n" +
                                                                        $"Speed {_rigidbody.linearVelocity.magnitude:0.00}\n" +
                                                                        $"RPM {Rpm:0.000}\n" +
                                                                        $"Brakes {(IsBrakeOn ? "ON" : "OFF")}, force {BrakeForce:0.00}");
        }
#endif
    }
    
}