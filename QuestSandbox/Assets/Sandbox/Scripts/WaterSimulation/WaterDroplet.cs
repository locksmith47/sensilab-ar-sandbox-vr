//  
//  WaterDroplet.cs
//
//	Copyright 2021 SensiLab, Monash University <sensilab@monash.edu>
//
//  This file is part of sensilab-ar-sandbox.
//
//  sensilab-ar-sandbox is free software: you can redistribute it and/or modify
//  it under the terms of the GNU General Public License as published by
//  the Free Software Foundation, either version 3 of the License, or
//  (at your option) any later version.
// 
//  sensilab-ar-sandbox is distributed in the hope that it will be useful,
//  but WITHOUT ANY WARRANTY; without even the implied warranty of
//  MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
//  GNU General Public License for more details.
// 
//  You should have received a copy of the GNU General Public License
//  along with sensilab-ar-sandbox.  If not, see <https://www.gnu.org/licenses/>.
//

using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace ARSandbox.WaterSimulation
{
    public class WaterDroplet : MonoBehaviour
    {
        public GameObject WaterDropletPhysicsPrefab;
        public const float DROPLET_RADIUS = 2.5f;
        // Multiplies the physics sphere's size (set by WaterSimulation to match the size it draws droplets at).
        public float PhysicsScale = 1f;

        // Gravity in sandbox space, where "down" is +Z (deeper). The original project set this as the global
        // physics gravity; the VR project keeps Unity's default (-Y) for the room, so droplets apply their own.
        public static readonly Vector3 SandboxGravity = new Vector3(0, 0, 100);

        private GameObject waterDropletPhysics;
        private Rigidbody physicsBody;
        private bool showMesh = false;

        void Start()
        {
            waterDropletPhysics = Instantiate(WaterDropletPhysicsPrefab, transform.position, Quaternion.identity);
            waterDropletPhysics.transform.localScale = WaterDropletPhysicsPrefab.transform.localScale * PhysicsScale;
            waterDropletPhysics.GetComponent<MeshRenderer>().enabled = showMesh;
            physicsBody = waterDropletPhysics.GetComponent<Rigidbody>();
            if (physicsBody != null) physicsBody.useGravity = false;
        }

        void FixedUpdate()
        {
            if (physicsBody != null) physicsBody.AddForce(SandboxGravity, ForceMode.Acceleration);
        }

        void Update()
        {
            transform.position = waterDropletPhysics.transform.position;
        }

        void OnDestroy()
        {
            Destroy(waterDropletPhysics);
            Destroy(gameObject);
            Destroy(this);
        }

        public void SetShowMesh(bool showMesh)
        {
            this.showMesh = showMesh;
            if (waterDropletPhysics != null)
            {
                waterDropletPhysics.GetComponent<MeshRenderer>().enabled = showMesh;
            }
        }

        // The physics sphere's velocity in sandbox units per second (zero until it exists).
        public Vector3 Velocity
        {
            get { return physicsBody != null ? physicsBody.linearVelocity : Vector3.zero; }
        }

        public void SetZPosition(float z)
        {
            Vector3 newPosition = transform.position;
            newPosition.z = z;
            transform.position = newPosition;
            waterDropletPhysics.transform.position = newPosition;
        }

        // Size of this droplet's metaball sprite (what the water colour is drawn from), relative to the prefab.
        // At 1 a lone droplet only just crosses the water threshold at its centre, so on the tray it showed as a
        // tiny blue dot. Bigger sprites make single drops read as small puddles; pools also spread a little wider.
        public float MetaballSpriteScale = 2.25f;

        void Awake()
        {
            transform.localScale = Vector3.Scale(transform.localScale, new Vector3(MetaballSpriteScale, MetaballSpriteScale, 1));
        }
    }
}
