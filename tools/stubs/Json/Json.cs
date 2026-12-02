namespace UnityEngine
{
    public static class JsonUtility
    {
        public static T FromJson<T>(string json) => default;
        public static string ToJson(object o, bool pretty) => "";
    }
}
