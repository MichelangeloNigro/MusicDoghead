using UnityEditor;
using UnityEngine;

[CustomPropertyDrawer(typeof(UnlockRequirement))]
public sealed class UnlockRequirementDrawer : PropertyDrawer
{
    private const float Gap = 2f;

    public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
    {
        return (VisibleFields(property) + 1) * (EditorGUIUtility.singleLineHeight + Gap);
    }

    public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
    {
        EditorGUI.BeginProperty(position, label, property);
        Rect row = new(position.x, position.y, position.width, EditorGUIUtility.singleLineHeight);
        property.isExpanded = EditorGUI.Foldout(row, property.isExpanded, label, true);
        if (!property.isExpanded) { EditorGUI.EndProperty(); return; }

        EditorGUI.indentLevel++;
        Draw(ref row, property.FindPropertyRelative("conditionType"));
        UnlockConditionType type = (UnlockConditionType)property.FindPropertyRelative("conditionType").enumValueIndex;
        if (type is UnlockConditionType.RunMetric or UnlockConditionType.AggregateRunMetric)
            Draw(ref row, property.FindPropertyRelative("metric"));
        if (type == UnlockConditionType.AggregateRunMetric)
            Draw(ref row, property.FindPropertyRelative("aggregation"));
        if (type == UnlockConditionType.ProfileMetric)
            Draw(ref row, property.FindPropertyRelative("profileMetric"));
        if (type == UnlockConditionType.RecordMetric)
            Draw(ref row, property.FindPropertyRelative("recordMetric"));

        if (type is UnlockConditionType.RunCount or UnlockConditionType.RunMetric or UnlockConditionType.AggregateRunMetric)
        {
            Draw(ref row, property.FindPropertyRelative("endReason"));
            Draw(ref row, property.FindPropertyRelative("trackId"), new GUIContent("Track Id (optional)"));
            Draw(ref row, property.FindPropertyRelative("difficulty"), new GUIContent("Difficulty (optional)"));
            Draw(ref row, property.FindPropertyRelative("minProgressNormalized"), new GUIContent("Min Progress (0 = none)"));
            Draw(ref row, property.FindPropertyRelative("maxProgressNormalized"), new GUIContent("Max Progress (0 = none)"));
            Draw(ref row, property.FindPropertyRelative("weeklyOnly"));
            Draw(ref row, property.FindPropertyRelative("includeAborted"));
        }
        else if (type == UnlockConditionType.RecordMetric)
        {
            Draw(ref row, property.FindPropertyRelative("trackId"), new GUIContent("Track Id (optional)"));
            Draw(ref row, property.FindPropertyRelative("difficulty"), new GUIContent("Difficulty (optional)"));
        }
        Draw(ref row, property.FindPropertyRelative("comparison"));
        Draw(ref row, property.FindPropertyRelative("value"));
        EditorGUI.indentLevel--;
        EditorGUI.EndProperty();
    }

    private static void Draw(ref Rect row, SerializedProperty property, GUIContent label = null)
    {
        row.y += EditorGUIUtility.singleLineHeight + Gap;
        EditorGUI.PropertyField(row, property, label ?? new GUIContent(property.displayName));
    }

    private static int VisibleFields(SerializedProperty property)
    {
        if (!property.isExpanded) return 0;
        UnlockConditionType type = (UnlockConditionType)property.FindPropertyRelative("conditionType").enumValueIndex;
        return type switch
        {
            UnlockConditionType.ProfileMetric => 4,
            UnlockConditionType.RecordMetric => 6,
            UnlockConditionType.RunCount => 10,
            UnlockConditionType.RunMetric => 11,
            UnlockConditionType.AggregateRunMetric => 12,
            _ => 4
        };
    }
}
