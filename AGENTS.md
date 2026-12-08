# Hollow Orbit Syndrome

- Prefer the shortest clear, robust solution with the least runtime work and unnecessary data duplication. Reuse existing assets and code where appropriate.
- Treat performance, memory use, and concise implementation as requirements. Avoid per-frame work, allocations, extra components, and abstractions unless the behavior needs them.
- Do not sacrifice correctness or maintainability for fewer lines. Verify the affected behavior; distinguish measured performance improvements from expected benefits.
- Author voxel prefab models in MagicaVoxel. Use the existing SMD component palette at `Assets/_Prefabs/SMD components/Resistor/resistorVoxel.png` and keep pivoting parts separate at the same voxel scale. Get the user's review before putting a new or revised model in the game.
