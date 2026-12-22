namespace IsometricTownSimulation.Intelligence;

[Flags]
internal enum Facts { None = 0, AtSupply = 1, Tools = 2, AtGoal = 4, Complete = 8 }
