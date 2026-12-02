namespace UnityEngine
{
    public class AssetBundle : Object
    {
        public static AssetBundle LoadFromFile(string path) => null;
        public T[] LoadAllAssets<T>() where T : Object => new T[0];
    }
}
