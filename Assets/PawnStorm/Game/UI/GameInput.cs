using UnityEngine;
using UnityEngine.InputSystem;

namespace PawnStorm.Game
{
    /// <summary>
    /// Game-screen controls: the "Game" map of the project-wide Input actions
    /// (Assets/Settings/InputSystem_Actions.inputactions). Keys and gamepad buttons are rebound there, not in code.
    /// </summary>
    public sealed class GameInput
    {
        public readonly InputAction Back, PreviousMove, NextMove, FirstMove, LastMove, FlipBoard;

        GameInput(InputActionMap map)
        {
            Back = map.FindAction("Back", true);
            PreviousMove = map.FindAction("PreviousMove", true);
            NextMove = map.FindAction("NextMove", true);
            FirstMove = map.FindAction("FirstMove", true);
            LastMove = map.FindAction("LastMove", true);
            FlipBoard = map.FindAction("FlipBoard", true);
        }

        /// <summary>The enabled "Game" map; null (reported) when the project-wide actions do not have it.</summary>
        public static GameInput Create()
        {
            InputActionMap map = InputSystem.actions != null ? InputSystem.actions.FindActionMap("Game") : null;
            if (map == null)
            {
                Debug.LogError("[Pawn Storm] Project-wide Input actions have no 'Game' map; game-screen keys are disabled.");
                return null;
            }
            map.Enable();
            return new GameInput(map);
        }
    }
}
