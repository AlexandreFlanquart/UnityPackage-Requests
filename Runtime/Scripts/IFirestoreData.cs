namespace MyUnityPackage.Requests
{
    /// <summary>
    /// Contract for any class that can be saved/loaded through the backend.
    /// </summary>
    /// <remarks>
    /// To make a new savable class:
    /// <list type="number">
    /// <item>Implement <see cref="IFirestoreData"/>.</item>
    /// <item>Add the <c>[Firebase.Firestore.FirestoreData]</c> attribute on the class.</item>
    /// <item>Add <c>[Firebase.Firestore.FirestoreProperty("field_name")]</c> on each persisted property
    /// (public get/set).</item>
    /// <item>Provide a public parameterless constructor (required by Firestore deserialization).</item>
    /// <item>Optional: expose <see cref="SchemaVersion"/> as a <c>[FirestoreProperty]</c> so migrations are possible.</item>
    /// </list>
    /// Prefer stable representations for enums (store an explicit value) so reordering enum members
    /// later does not corrupt already-saved documents.
    /// </remarks>
    public interface IFirestoreData
    {
        /// <summary>
        /// Version of the data schema for this class. Bump it whenever the persisted shape changes so
        /// loaders can migrate older documents. Persist it with <c>[FirestoreProperty("schemaVersion")]</c>.
        /// Defaults to 0, not versioned, for a class that does not declare it.
        /// </summary>
        int SchemaVersion => 0;
    }
}
