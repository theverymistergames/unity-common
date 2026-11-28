using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using MisterGames.Common.Attributes;
using MisterGames.Common.Maths;
using UnityEngine;

namespace MisterGames.Character.View {

    [CreateAssetMenu(fileName = nameof(MotionCaptureClip), menuName = "MisterGames/Mocap/" + nameof(MotionCaptureClip))]
    public sealed class MotionCaptureClip : ScriptableObject {

        [Header("Input Data")]
        [SerializeField] private TextAsset _rotationData;
        [SerializeField] private TextAsset _accelerationData;
        
        [Header("Import Settings")]
        [SerializeField] private bool _allowRotation = true;
        [SerializeField] private bool _allowTranslation = true;
        [SerializeField] private RotationSource _rotationSource;
        [SerializeField] private float _rotationAmplitude = 1f;
        [SerializeField] private float _velocityAmplitude = 1f;
        [SerializeField] private Vector3 _rotationSensitivity = Vector3.one;
        [SerializeField] private bool _removeRotationZ;
        [SerializeField] [Min(0f)] private float _rotationSmoothing = 20f;
        [SerializeField] [Min(0f)] private float _positionSmoothing = 20f;
        [SerializeField] [Min(0.001f)] private float _resolutionDeltaTime = 0.05f;
        [SerializeField] private float _speed = 1f;
        [SerializeField] [MinMaxSlider(0f, 1f)] private Vector2 _crop = new Vector2(0f, 1f);

        [Header("Output Data")]
        [SerializeField] [ReadOnly] private float _duration;
        [SerializeField] [ReadOnly] private KeyFrame _offset;
        [SerializeField] [ReadOnly(isCollection: true)] private List<KeyFrame> _keyFrames;
        
        [Serializable]
        private struct KeyFrame {
            public Vector3 position;
            public Quaternion rotation;
        }
        
        private enum RotationSource {
            Gyroscope,
            OrientationQuaternion,
            OrientationRollPitchYaw,
        }

        public float Duration => _speed is < 0f or > 0f 
            ? _duration / Mathf.Abs(_speed) 
            : 0f;

        public Vector3 EvaluatePosition(float t) {
            int count = _keyFrames.Count;
            if (count <= 0) return Vector3.zero;
            
            GetKeyFrameIndex(t, count, out int i, out float f);
            
            return (i + 1 < count 
                ? Vector3.Lerp(_keyFrames[i].position, _keyFrames[i + 1].position, f) 
                : _keyFrames[i].position) + _offset.position;
        }
        
        public Quaternion EvaluateRotation(float t) {
            int count = _keyFrames.Count;
            if (count <= 0) return Quaternion.identity;
            
            GetKeyFrameIndex(t, count, out int i, out float f);
            
            return (i + 1 < count
                ? Quaternion.Slerp(_keyFrames[i].rotation, _keyFrames[i + 1].rotation, f)
                : _keyFrames[i].rotation) * _offset.rotation;
        }

        /// <summary>
        /// Key frames are placed from 0 to 1 with the step of 1 / (count - 1), so the last frame is exactly at t = 1
        /// and the last segment is interpolated as well.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void GetKeyFrameIndex(float t, int count, out int index, out float fraction) {
            t = Mathf.Clamp01(_speed > 0f ? t : _speed < 0f ? 1f - t : 0f);
            
            float position = t * (count - 1);
            index = Mathf.Min(Mathf.FloorToInt(position), count - 1);
            fraction = position - index;
        }
        
#if UNITY_EDITOR
        private void OnValidate() {
            _keyFrames.Clear();

            using var rotationReader = _rotationData != null 
                ? new StreamReader(UnityEditor.AssetDatabase.GetAssetPath(_rotationData))
                : null;
            
            using var accelerationReader = _accelerationData != null
                ? new StreamReader(UnityEditor.AssetDatabase.GetAssetPath(_accelerationData))
                : null;

            rotationReader?.ReadLine();
            accelerationReader?.ReadLine();
            
            float timer = 0f;
            float prevTimeRot = -1f;
            float prevTimeAcc = -1f;
            
            var totalPosition = Vector3.zero;
            var totalRotation = Quaternion.identity;

            var smoothedRotation = Quaternion.identity;
            var smoothedPosition = Vector3.zero;
            
            while (true) {
                float dt = _resolutionDeltaTime;

                bool hasNextRot = false;
                bool hasNextAcc = false;

                var frameRotation = totalRotation;
                var framePosition = totalPosition;

                while (_allowRotation && rotationReader?.ReadLine() is { } rotationLine && !rotationReader.EndOfStream) {
                    ReadOnlySpan<string> line = rotationLine.Split(',');

                    float t = ReadTime(line);
                    var eulers = ReadRotation(line, _rotationSource);
                    eulers.x *= _rotationSensitivity.x;
                    eulers.y *= _rotationSensitivity.y;
                    eulers.z *= _rotationSensitivity.z;
                    
                    var prevTotalRotation = totalRotation;
                    
                    switch (_rotationSource) {
                        case RotationSource.Gyroscope:
                            totalRotation *= Quaternion.Euler(_rotationAmplitude * eulers * (t - prevTimeRot));
                            break;
                    
                        case RotationSource.OrientationRollPitchYaw:
                        case RotationSource.OrientationQuaternion:
                            totalRotation = Quaternion.Euler(eulers);
                            break;
                    }
                    
                    if (t < timer) {
                        prevTimeRot = t;
                        continue;
                    }
                    
                    hasNextRot = true;
                    frameRotation = Quaternion.Slerp(prevTotalRotation, totalRotation, (timer - prevTimeRot) / (t - prevTimeRot));
                    prevTimeRot = t;
                    break;
                }
                
                while (_allowTranslation && accelerationReader?.ReadLine() is { } accelerationLine && !accelerationReader.EndOfStream) {
                    ReadOnlySpan<string> line = accelerationLine.Split(',');

                    float t = ReadTime(line);
                    var acceleration = ReadAcceleration(line);
                    var prevTotalPosition = totalPosition;
                    
                    totalPosition += _velocityAmplitude * (acceleration * (t - prevTimeAcc) * (t - prevTimeAcc) * 0.5f);
                    
                    if (t < timer) {
                        prevTimeAcc = t;
                        continue;
                    }
                    
                    hasNextAcc = true;
                    framePosition = Vector3.Lerp(prevTotalPosition, totalPosition, (timer - prevTimeAcc) / (t - prevTimeAcc));
                    prevTimeAcc = t;
                    break;
                }

                if (_removeRotationZ) {
                    frameRotation = Quaternion.Euler(frameRotation.eulerAngles.WithZ(0f));
                }
                
                smoothedRotation = Quaternion.Slerp(smoothedRotation, frameRotation, _rotationSmoothing * dt);
                smoothedPosition = Vector3.Lerp(smoothedPosition, framePosition, _positionSmoothing * dt);
                
                _keyFrames.Add(new KeyFrame { position = smoothedPosition, rotation = smoothedRotation });
                
                if (!hasNextAcc && !hasNextRot) break;
                
                timer += dt;
            }

            _duration = Mathf.Max(0f,(_crop.y - _crop.x) * timer);
            
            int count = _keyFrames.Count;
            int lowerIndex = Mathf.FloorToInt(_crop.x * count);
            int upperIndex = Mathf.FloorToInt(_crop.y * count);
            
            if (_crop.y < 1f && upperIndex + 1 < count) {
                _keyFrames.RemoveRange(upperIndex + 1, count - upperIndex - 1);
            }
            
            count = _keyFrames.Count;

            if (_crop.x > 0f && count > 0) {
                _keyFrames.RemoveRange(0, Math.Min(lowerIndex, count - 1));
            }
            
            if (_keyFrames.Count > 0) {
                _offset.position = -_keyFrames[0].position;
                _offset.rotation = Quaternion.Inverse(_keyFrames[0].rotation);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static float ReadTime(ReadOnlySpan<string> line) {
            return float.Parse(line[1], CultureInfo.InvariantCulture.NumberFormat);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector3 ReadAcceleration(ReadOnlySpan<string> line) {
            return new Vector3(
                float.Parse(line[4], CultureInfo.InvariantCulture.NumberFormat),
                float.Parse(line[3], CultureInfo.InvariantCulture.NumberFormat),
                float.Parse(line[2], CultureInfo.InvariantCulture.NumberFormat)
            );
        }
        
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector3 ReadRotation(ReadOnlySpan<string> line, RotationSource source) {
            switch (source) {
                case RotationSource.Gyroscope:
                    return Mathf.Rad2Deg * new Vector3(
                        float.Parse(line[4], CultureInfo.InvariantCulture.NumberFormat),
                        float.Parse(line[3], CultureInfo.InvariantCulture.NumberFormat),
                        float.Parse(line[2], CultureInfo.InvariantCulture.NumberFormat)
                    );

                case RotationSource.OrientationQuaternion:
                    return new Quaternion(
                        float.Parse(line[4], CultureInfo.InvariantCulture.NumberFormat),
                        float.Parse(line[3], CultureInfo.InvariantCulture.NumberFormat),
                        float.Parse(line[2], CultureInfo.InvariantCulture.NumberFormat),
                        float.Parse(line[5], CultureInfo.InvariantCulture.NumberFormat)
                    ).eulerAngles;

                case RotationSource.OrientationRollPitchYaw:
                    return Mathf.Rad2Deg * new Vector3(
                        float.Parse(line[6], CultureInfo.InvariantCulture.NumberFormat),
                        float.Parse(line[8], CultureInfo.InvariantCulture.NumberFormat),
                        float.Parse(line[7], CultureInfo.InvariantCulture.NumberFormat)
                    );

                default:
                    throw new ArgumentOutOfRangeException();
            }
        }
#endif
    }
    
}