
using SneakySquirrelLabs.MinMaxRangeAttribute;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;

[CreateAssetMenu(fileName = "Untitled Dataset", menuName = "Cad2Render/Material randomizer Data/New Missing part randomize Data", order = 7)]
public class MissingPartData: ScriptableObject
{
    [Tooltip("Chance the part is missing.")]
    [Range(0, 1)]
    public float missingChance = 0.5f;

    [Tooltip("true = the whole object the randomizer is applied to goes missing at once (one draw per instance), " +
             "false = every sub object with a renderer can go missing on its own (one draw per sub object).")]
    public bool applyOnInstance = false;
}
