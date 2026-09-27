using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using ProjectMine.Voxel;
using UnityEngine;

namespace ProjectMine.Save
{
    /// <summary>
    /// 굴착된 복셀 상태를 "생성 결과와 다른 칸"만 모아 기록한다.
    ///
    /// 전체 163,840칸을 통째로 저장할 이유가 없다. 생성이 (좌표, 시드) 만의 결정론적 함수라
    /// 초기 상태는 불러올 때 다시 만들면 되고, 파일에 남길 것은 플레이어가 바꾼 차이뿐이다.
    /// 기준값은 <see cref="VoxelWorld.PristineBlockAt"/> 이다.
    ///
    /// 바이트 배치 (전부 리틀 엔디언):
    ///   [int32] 청크 수
    ///   청크마다:
    ///     [sbyte] cx, [sbyte] cy, [sbyte] cz     청크 좌표 (cx 0~3 / cy -3~-1 / cz 0~3)
    ///     [uint16] 이 청크에서 바뀐 칸 수
    ///     바뀐 칸마다:
    ///       [uint16] 청크 안 인덱스 (0~4095)
    ///       [byte]   블록 종류
    ///
    /// 칸 하나에 3바이트다. 좌표를 청크 기준 지역 인덱스로 줄인 덕이다.
    /// 월드 절대 좌표를 그대로 쓰면 칸당 7바이트가 된다.
    /// 마지막에 GZip 을 씌운다. 판 자리는 대부분 Air(0) 이고 공간적으로 뭉쳐 있어 잘 줄어든다.
    /// </summary>
    public static class VoxelDelta
    {
        /// <summary>바뀐 칸 하나가 차지하는 바이트 (압축 전).</summary>
        public const int BytesPerChange = 3;

        /// <summary>청크 하나의 머리말 바이트 (압축 전).</summary>
        public const int BytesPerChunkHeader = 5;

        public struct EncodeResult
        {
            public byte[] Bytes;          // GZip 까지 끝난 것
            public int ChangedBlocks;
            public int ChangedChunks;
            public int RawBytes;          // 압축 전
        }

        /// <summary>월드를 훑어 생성 결과와 다른 칸을 모은다.</summary>
        public static EncodeResult Encode(VoxelWorld world, int seed)
        {
            var perChunk = new List<(Chunk chunk, List<(ushort index, byte type)> changes)>();
            int total = 0;

            foreach (var chunk in world.Chunks)
            {
                List<(ushort, byte)> changes = null;
                Vector3Int origin = chunk.Origin;

                for (int ly = 0; ly < Chunk.Size; ly++)
                for (int lz = 0; lz < Chunk.Size; lz++)
                for (int lx = 0; lx < Chunk.Size; lx++)
                {
                    BlockType actual = chunk.GetLocal(lx, ly, lz);
                    BlockType pristine = VoxelWorld.PristineBlockAt(
                        origin.x + lx, origin.y + ly, origin.z + lz, seed);
                    if (actual == pristine) continue;

                    changes ??= new List<(ushort, byte)>();
                    changes.Add(((ushort)LocalIndex(lx, ly, lz), (byte)actual));
                }

                if (changes == null) continue;
                perChunk.Add((chunk, changes));
                total += changes.Count;
            }

            byte[] raw;
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write(perChunk.Count);
                foreach (var (chunk, changes) in perChunk)
                {
                    writer.Write((sbyte)chunk.Coord.x);
                    writer.Write((sbyte)chunk.Coord.y);
                    writer.Write((sbyte)chunk.Coord.z);
                    writer.Write((ushort)changes.Count);
                    foreach (var (index, type) in changes)
                    {
                        writer.Write(index);
                        writer.Write(type);
                    }
                }
                writer.Flush();
                raw = stream.ToArray();
            }

            return new EncodeResult
            {
                Bytes = Compress(raw),
                ChangedBlocks = total,
                ChangedChunks = perChunk.Count,
                RawBytes = raw.Length,
            };
        }

        /// <summary>
        /// 갓 생성된 월드에 델타를 덮어쓴다. 호출한 쪽이 이어서 FlushDirtyChunks 를 불러야 메쉬가 갱신된다.
        /// 되돌린 칸 수를 반환한다.
        /// </summary>
        public static int Apply(byte[] compressed, VoxelWorld world)
        {
            if (compressed == null || compressed.Length == 0) return 0;

            byte[] raw = Decompress(compressed);
            int applied = 0;

            using (var stream = new MemoryStream(raw))
            using (var reader = new BinaryReader(stream))
            {
                int chunkCount = reader.ReadInt32();
                for (int c = 0; c < chunkCount; c++)
                {
                    int cx = reader.ReadSByte();
                    int cy = reader.ReadSByte();
                    int cz = reader.ReadSByte();
                    int changeCount = reader.ReadUInt16();

                    var origin = new Vector3Int(cx * Chunk.Size, cy * Chunk.Size, cz * Chunk.Size);
                    for (int i = 0; i < changeCount; i++)
                    {
                        int index = reader.ReadUInt16();
                        var type = (BlockType)reader.ReadByte();
                        FromLocalIndex(index, out int lx, out int ly, out int lz);

                        // 월드 좌표로 넣는다. 이웃 청크 Dirty 표시까지 SetBlock 이 처리한다.
                        world.SetBlock(origin.x + lx, origin.y + ly, origin.z + lz, type);
                        applied++;
                    }
                }
            }
            return applied;
        }

        // Chunk.Index 와 같은 배치여야 한다 (x + z*Size + y*Size*Size).
        static int LocalIndex(int lx, int ly, int lz) =>
            lx + lz * Chunk.Size + ly * Chunk.Size * Chunk.Size;

        static void FromLocalIndex(int index, out int lx, out int ly, out int lz)
        {
            lx = index % Chunk.Size;
            lz = index / Chunk.Size % Chunk.Size;
            ly = index / (Chunk.Size * Chunk.Size);
        }

        public static byte[] Compress(byte[] raw)
        {
            using var output = new MemoryStream();
            // UnityEngine 에도 CompressionLevel 이 있어서 이름이 겹친다. 정규화해서 쓴다.
            using (var gzip = new GZipStream(output, System.IO.Compression.CompressionLevel.Optimal))
                gzip.Write(raw, 0, raw.Length);
            return output.ToArray();
        }

        public static byte[] Decompress(byte[] compressed)
        {
            using var input = new MemoryStream(compressed);
            using var gzip = new GZipStream(input, CompressionMode.Decompress);
            using var output = new MemoryStream();
            gzip.CopyTo(output);
            return output.ToArray();
        }
    }
}
