using System;
using System.Collections.Generic;
using UnityEngine;

namespace FishMMO.Shared
{
    public enum CameraMode
    {
        TopDown,
        ThirdPerson
    }

    /// <summary>
    /// Hybrid camera controller supporting both Top-Down (Albion/Corepunk) and Third-Person views.
    /// Handles character following, orbiting, zoom, and obstruction handling.
    /// </summary>
    public class KCCCamera : MonoBehaviour
    {
        [Header("Camera Mode")]
        /// <summary>
        /// The current mode of the camera. TopDown locks rotation, ThirdPerson allows free looking.
        /// </summary>
        public CameraMode CurrentMode = CameraMode.TopDown;

        [Header("Top-Down Settings")]
        /// <summary>
        /// Fixed vertical angle for Top-Down mode.
        /// </summary>
        [Range(10f, 89f)]
        public float TopDownVerticalAngle = 55f;
        /// <summary>
        /// Fixed horizontal angle for Top-Down mode (e.g., 45 for isometric).
        /// </summary>
        [Range(-180f, 180f)]
        public float TopDownHorizontalAngle = 45f;

        [Header("Framing")]
        /// <summary>
        /// Offset for camera framing relative to the follow point.
        /// </summary>
        public Vector2 FollowPointFraming = new Vector2(0f, 1.5f); // Ajustado para focar no corpo
        /// <summary>
        /// Sharpness for following movement (higher = snappier).
        /// </summary>
        public float FollowingSharpness = 10000f;

        [Header("Distance")]
        /// <summary>
        /// Default camera distance from the target.
        /// </summary>
        public float DefaultDistance = 15f; // Aumentado para o padrão Top-Down
        /// <summary>
        /// Minimum allowed camera distance.
        /// </summary>
        public float MinDistance = 2f;
        /// <summary>
        /// Maximum allowed camera distance.
        /// </summary>
        public float MaxDistance = 25f; // Aumentado para permitir mais zoom out
        /// <summary>
        /// Speed at which camera distance changes (zoom).
        /// </summary>
        public float DistanceMovementSpeed = 5f;
        /// <summary>
        /// Sharpness for distance movement smoothing.
        /// </summary>
        public float DistanceMovementSharpness = 10f;

        [Header("Third-Person Rotation")]
        /// <summary>
        /// Invert horizontal rotation input.
        /// </summary>
        public bool InvertX = false;
        /// <summary>
        /// Invert vertical rotation input.
        /// </summary>
        public bool InvertY = false;
        /// <summary>
        /// Default vertical angle for camera.
        /// </summary>
        [Range(-89f, 89f)]
        public float DefaultVerticalAngle = 20f;
        /// <summary>
        /// Minimum vertical angle for camera.
        /// </summary>
        [Range(-89f, 89f)]
        public float MinVerticalAngle = -89f;
        /// <summary>
        /// Maximum vertical angle for camera.
        /// </summary>
        [Range(-89f, 89f)]
        public float MaxVerticalAngle = 89f;
        /// <summary>
        /// Speed of camera rotation.
        /// </summary>
        public float RotationSpeed = 1f;
        /// <summary>
        /// Sharpness for rotation smoothing.
        /// </summary>
        public float RotationSharpness = 10000f;
        /// <summary>
        /// If true, camera rotates with physics mover.
        /// </summary>
        public bool RotateWithPhysicsMover = false;

        [Header("Obstruction")]
        /// <summary>
        /// Radius for obstruction sphere cast.
        /// </summary>
        public float ObstructionCheckRadius = 0.2f;
        /// <summary>
        /// Layers to check for camera obstructions.
        /// </summary>
        public LayerMask ObstructionLayers = -1;
        /// <summary>
        /// Sharpness for obstruction smoothing.
        /// </summary>
        public float ObstructionSharpness = 10000f;
        /// <summary>
        /// Colliders to ignore when checking for obstructions.
        /// </summary>
        public List<Collider> IgnoredColliders = new List<Collider>();

        /// <summary>
        /// The camera's transform.
        /// </summary>
        public Transform Transform { get; private set; }
        /// <summary>
        /// The transform the camera follows/orbits around.
        /// </summary>
        public Transform FollowTransform { get; private set; }

        /// <summary>
        /// The current planar (horizontal) direction of the camera.
        /// </summary>
        public Vector3 PlanarDirection { get; set; }
        /// <summary>
        /// The target camera distance (zoom).
        /// </summary>
        public float TargetDistance { get; set; }

        private bool _distanceIsObstructed;
        private float _currentDistance;
        private float _targetVerticalAngle;
        private int _obstructionCount;
        private RaycastHit[] _obstructions = new RaycastHit[MaxObstructions];
        private Vector3 _currentFollowPosition;

        private const int MaxObstructions = 32;

        void OnValidate()
        {
            DefaultDistance = Mathf.Clamp(DefaultDistance, MinDistance, MaxDistance);
            DefaultVerticalAngle = Mathf.Clamp(DefaultVerticalAngle, MinVerticalAngle, MaxVerticalAngle);
        }

        void Awake()
        {
            Transform = this.transform;

            _currentDistance = DefaultDistance;
            TargetDistance = _currentDistance;

            _targetVerticalAngle = CurrentMode == CameraMode.TopDown ? TopDownVerticalAngle : DefaultVerticalAngle;

            PlanarDirection = Vector3.forward;
        }

        public void SetFollowTransform(Transform t)
        {
            FollowTransform = t;
            if (FollowTransform != null)
            {
                PlanarDirection = FollowTransform.forward;
                _currentFollowPosition = FollowTransform.position;
            }
        }

        public void UpdateWithInput(float deltaTime, float zoomInput, Vector3 rotationInput)
        {
            if (!FollowTransform)
            {
                return;
            }

            // Invert rotation input if necessary
            rotationInput = InvertRotationInput(rotationInput);

            // Process horizontal and vertical rotation based on current mode
            Quaternion targetRotation = ProcessRotation(rotationInput, deltaTime);

            // Apply the rotation to the transform
            Transform.rotation = targetRotation;

            // Process zoom input
            HandleZoom(zoomInput, deltaTime);

            // Handle the smooth follow position
            UpdateFollowPosition(deltaTime);

            // Handle obstructions
            HandleObstructions(deltaTime);

            // Calculate the final camera position, including framing adjustments
            Vector3 targetPosition = CalculateTargetPosition(targetRotation);
            Transform.position = targetPosition;
        }

        private Vector3 InvertRotationInput(Vector3 input)
        {
            if (InvertX) input.x *= -1f;
            if (InvertY) input.y *= -1f;
            return input;
        }

        private Quaternion ProcessRotation(Vector3 rotationInput, float deltaTime)
        {
            if (CurrentMode == CameraMode.TopDown)
            {
                // Top-Down: Ignora input do mouse e trava nos ângulos configurados
                Quaternion fixedRotation = Quaternion.Euler(TopDownVerticalAngle, TopDownHorizontalAngle, 0f);
                
                // Atualiza a direção planar para que a movimentação do personagem possa se basear na câmera (se necessário)
                PlanarDirection = fixedRotation * Vector3.forward;
                PlanarDirection = Vector3.Cross(FollowTransform.up, Vector3.Cross(PlanarDirection, FollowTransform.up));
                
                return Quaternion.Slerp(Transform.rotation, fixedRotation, 1f - Mathf.Exp(-RotationSharpness * deltaTime));
            }
            else
            {
                // Third-Person: Rotaciona livremente com o input do mouse
                Quaternion planarRotation = Quaternion.Euler(FollowTransform.up * (rotationInput.x * RotationSpeed));
                PlanarDirection = planarRotation * PlanarDirection;
                PlanarDirection = Vector3.Cross(FollowTransform.up, Vector3.Cross(PlanarDirection, FollowTransform.up));
                planarRotation = Quaternion.LookRotation(PlanarDirection, FollowTransform.up);

                _targetVerticalAngle -= rotationInput.y * RotationSpeed;
                _targetVerticalAngle = Mathf.Clamp(_targetVerticalAngle, MinVerticalAngle, MaxVerticalAngle);
                Quaternion verticalRotation = Quaternion.Euler(_targetVerticalAngle, 0, 0);

                return Quaternion.Slerp(Transform.rotation, planarRotation * verticalRotation, 1f - Mathf.Exp(-RotationSharpness * deltaTime));
            }
        }

        private void HandleZoom(float zoomInput, float deltaTime)
        {
            if (_distanceIsObstructed && Mathf.Abs(zoomInput) > 0f)
            {
                TargetDistance = _currentDistance;
            }

            TargetDistance += zoomInput * DistanceMovementSpeed;
            TargetDistance = Mathf.Clamp(TargetDistance, MinDistance, MaxDistance);
        }

        private void UpdateFollowPosition(float deltaTime)
        {
            _currentFollowPosition = Vector3.Lerp(_currentFollowPosition, FollowTransform.position, 1f - Mathf.Exp(-FollowingSharpness * deltaTime));
        }

        private void HandleObstructions(float deltaTime)
        {
            RaycastHit closestHit = new RaycastHit();
            closestHit.distance = Mathf.Infinity;

            Vector3 playerToCameraDir = transform.position - _currentFollowPosition;
            playerToCameraDir.Normalize();

            _obstructionCount = Physics.SphereCastNonAlloc(_currentFollowPosition, ObstructionCheckRadius, playerToCameraDir, _obstructions, TargetDistance, ObstructionLayers, QueryTriggerInteraction.Ignore);

            for (int i = 0; i < _obstructionCount; i++)
            {
                if (!IsColliderIgnored(_obstructions[i].collider) && _obstructions[i].distance < closestHit.distance && _obstructions[i].distance > 0)
                {
                    closestHit = _obstructions[i];
                }
            }

            if (closestHit.distance < Mathf.Infinity)
            {
                _distanceIsObstructed = true;
                _currentDistance = Mathf.Lerp(_currentDistance, closestHit.distance, 1 - Mathf.Exp(-ObstructionSharpness * deltaTime));
            }
            else
            {
                _distanceIsObstructed = false;
                _currentDistance = Mathf.Lerp(_currentDistance, TargetDistance, 1 - Mathf.Exp(-DistanceMovementSharpness * deltaTime));
            }
        }

        private bool IsColliderIgnored(Collider collider)
        {
            return IgnoredColliders.Contains(collider);
        }

        private Vector3 CalculateTargetPosition(Quaternion targetRotation)
        {
            Vector3 targetPosition = _currentFollowPosition - (targetRotation * Vector3.forward * _currentDistance);
            if (TargetDistance > 0.0f)
            {
                targetPosition += Transform.right * FollowPointFraming.x;
                targetPosition += Transform.up * FollowPointFraming.y;
            }
            return targetPosition;
        }
    }
}