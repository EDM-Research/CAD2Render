using UnityEngine;
using System.Collections.Generic;
using System.IO;
using System.Text;

/// <summary>
/// Writes triangle meshes as binary little endian PLY (vertex x y z, nx ny nz, texture_u texture_v; faces as
/// "vertex_indices" lists), the format used by the BOP toolkit. Binary avoids locale problems (decimal commas)
/// and keeps large models small and fast to write.
/// </summary>
public class PLYExporter
{
    /// <summary>Writes the mesh in its own (local) space. Normals and uvs are optional (written as 0 when missing).</summary>
    public static void MeshToFile(Mesh m, string filename)
    {
        // read every array once: m.vertices etc. return a new copy on every access
        var positions = new List<Vector3>(m.vertices);
        var normals = new List<Vector3>(m.normals);
        var uvs = new List<Vector2>(m.uv);
        var triangles = new List<int>();
        for (int subMesh = 0; subMesh < m.subMeshCount; ++subMesh)
            if (m.GetTopology(subMesh) == MeshTopology.Triangles)
                triangles.AddRange(m.GetTriangles(subMesh));
        WritePly(filename, positions, normals, uvs, triangles);
    }

    /// <summary>
    /// positions: one per vertex. normals / uvs: one per vertex, or empty when not available.
    /// triangles: 3 vertex indices per triangle.
    /// </summary>
    public static void WritePly(string filename, List<Vector3> positions, List<Vector3> normals, List<Vector2> uvs, List<int> triangles)
    {
        int vertexCount = positions.Count;
        bool hasNormals = normals != null && normals.Count == vertexCount;
        bool hasUVs = uvs != null && uvs.Count == vertexCount;

        var header = new StringBuilder();
        header.Append("ply\n");
        header.Append("format binary_little_endian 1.0\n");
        header.Append("comment Generated with Cad2Render\n");
        header.Append("element vertex ").Append(vertexCount).Append('\n');
        header.Append("property float x\nproperty float y\nproperty float z\n");
        if (hasNormals)
            header.Append("property float nx\nproperty float ny\nproperty float nz\n");
        if (hasUVs)
            header.Append("property float texture_u\nproperty float texture_v\n");
        header.Append("element face ").Append(triangles.Count / 3).Append('\n');
        header.Append("property list uchar int vertex_indices\n");
        header.Append("end_header\n");

        using (var stream = new FileStream(filename, FileMode.Create, FileAccess.Write))
        using (var writer = new BinaryWriter(stream))
        {
            writer.Write(Encoding.ASCII.GetBytes(header.ToString()));
            for (int i = 0; i < vertexCount; ++i)
            {
                writer.Write(positions[i].x); writer.Write(positions[i].y); writer.Write(positions[i].z);
                if (hasNormals) { writer.Write(normals[i].x); writer.Write(normals[i].y); writer.Write(normals[i].z); }
                if (hasUVs) { writer.Write(uvs[i].x); writer.Write(uvs[i].y); }
            }
            for (int i = 0; i + 2 < triangles.Count; i += 3)
            {
                writer.Write((byte)3);
                writer.Write(triangles[i]); writer.Write(triangles[i + 1]); writer.Write(triangles[i + 2]);
            }
        }
    }
}
