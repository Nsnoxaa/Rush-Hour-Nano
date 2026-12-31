#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Text;
using UnityEditor;
using UnityEngine;

// GRIDLOCK CITY - reliable campaign builder.
// This version deliberately runs synchronously from the Tools menu so Unity
// cannot silently start an async build with no visible feedback.
public static class GridlockCampaignBuilder
{
    private const string FullDatabaseUrl =
        "https://www.michaelfogleman.com/static/rush/rush.txt.gz";

    private const string CampaignAssetPath =
        "Assets/GridlockCity/Resources/campaign1000.txt";

    private const string ResourceDirectory =
        "Assets/GridlockCity/Resources";

    private const int ExpectedDatabaseRows = 2577412;

    private sealed class Candidate
    {
        public int moves;
        public string board;
        public int states;
        public int movablePieces;
        public int pieces;
        public int empties;
        public long sequence;
    }

    private sealed class Bucket
    {
        public int minMoves;
        public int maxMoves;
        public int quota;
        public int seen;
        public readonly List<Candidate> sample = new List<Candidate>();
        public readonly System.Random random;

        public Bucket(int minMoves, int maxMoves, int quota, int seed)
        {
            this.minMoves = minMoves;
            this.maxMoves = maxMoves;
            this.quota = quota;
            this.random = new System.Random(seed);
        }

        public bool Matches(int moves)
        {
            return moves >= minMoves && moves <= maxMoves;
        }
    }

    [MenuItem("Tools/Gridlock City/Build / Repair 1,000-Level Campaign")]
    public static void BuildFromMenu()
    {
        bool proceed = EditorUtility.DisplayDialog(
            "Build Gridlock City Campaign",
            "This will REPLACE campaign1000.txt with a curated 1,000-level campaign " +
            "built from Michael Fogleman's full Rush Hour database.\n\n" +
            "The download is about 33 MB and Unity may look busy for a minute or two. " +
            "A progress bar will appear.\n\nContinue?",
            "Build Campaign",
            "Cancel");

        if (!proceed)
            return;

        BuildCampaign();
    }

    [MenuItem("Tools/Gridlock City/Validate Current Campaign")]
    public static void ValidateCurrentCampaign()
    {
        if (!File.Exists(CampaignAssetPath))
        {
            EditorUtility.DisplayDialog(
                "Gridlock City",
                "campaign1000.txt is missing.",
                "OK");
            return;
        }

        string[] lines = File.ReadAllLines(CampaignAssetPath);
        int valid = 0;
        int firstMoves = -1;
        int lastMoves = -1;

        for (int i = 0; i < lines.Length; i++)
        {
            int moves;
            string board;
            int states;

            if (!TryParseLine(lines[i], out moves, out board, out states))
                continue;

            if (valid == 0)
                firstMoves = moves;

            lastMoves = moves;
            valid++;
        }

        string warning = "";
        if (valid == 1000 && firstMoves >= 38)
        {
            warning =
                "\n\nWARNING: This looks like the hard-only rush1000 preview, not the curated campaign. " +
                "Use Build / Repair 1,000-Level Campaign.";
        }

        EditorUtility.DisplayDialog(
            "Campaign Validation",
            "Valid rows: " + valid +
            "\nLevel 1 optimal moves: " + firstMoves +
            "\nLevel 1000 optimal moves: " + lastMoves + warning,
            "OK");
    }

    private static Bucket[] CreateBuckets()
    {
        return new Bucket[]
        {
            new Bucket(5,  7,  40, 101),
            new Bucket(8,  9,  80, 102),
            new Bucket(10, 11, 130, 103),
            new Bucket(12, 14, 150, 104),
            new Bucket(15, 18, 150, 105),
            new Bucket(19, 22, 150, 106),
            new Bucket(23, 27, 120, 107),
            new Bucket(28, 32,  80, 108),
            new Bucket(33, 37,  60, 109),
            new Bucket(38, 42,  30, 110),
            new Bucket(43, 51,  10, 111)
        };
    }

    private static void BuildCampaign()
    {
        try
        {
            Directory.CreateDirectory(ResourceDirectory);
            Bucket[] buckets = CreateBuckets();
            long sequence = 0;

            EditorUtility.DisplayProgressBar(
                "Gridlock City",
                "Connecting to full Rush Hour database…",
                0.01f);

            using (HttpClient client = new HttpClient())
            {
                client.Timeout = TimeSpan.FromMinutes(10);

                using (Stream compressed = client.GetStreamAsync(FullDatabaseUrl).GetAwaiter().GetResult())
                using (GZipStream gzip = new GZipStream(compressed, CompressionMode.Decompress))
                using (StreamReader reader = new StreamReader(gzip))
                {
                    string line;

                    while ((line = reader.ReadLine()) != null)
                    {
                        sequence++;

                        if ((sequence % 5000) == 0)
                        {
                            float progress = Mathf.Clamp01(sequence / (float)ExpectedDatabaseRows);
                            EditorUtility.DisplayProgressBar(
                                "Gridlock City",
                                "Scanning full database… " + sequence.ToString("N0") +
                                " / ~" + ExpectedDatabaseRows.ToString("N0") + " rows",
                                progress * 0.90f);
                        }

                        int moves;
                        string board;
                        int states;

                        if (!TryParseLine(line, out moves, out board, out states))
                            continue;

                        // Classic campaign only: reject fixed-wall boards.
                        if (board.IndexOf('x') >= 0)
                            continue;

                        Bucket bucket = null;

                        for (int b = 0; b < buckets.Length; b++)
                        {
                            if (buckets[b].Matches(moves))
                            {
                                bucket = buckets[b];
                                break;
                            }
                        }

                        if (bucket == null)
                            continue;

                        Candidate candidate = new Candidate();
                        candidate.moves = moves;
                        candidate.board = board;
                        candidate.states = states;
                        candidate.movablePieces = CountMovablePieces(board);
                        candidate.pieces = CountPieces(board);
                        candidate.empties = CountEmpties(board);
                        candidate.sequence = sequence;

                        // Opening levels should visibly have choices.
                        if (moves <= 9 && candidate.movablePieces < 2)
                            continue;

                        ReservoirAdd(bucket, candidate);
                    }
                }
            }

            EditorUtility.DisplayProgressBar(
                "Gridlock City",
                "Curating 1,000 fixed levels…",
                0.94f);

            List<Candidate> campaign = new List<Candidate>(1000);

            for (int i = 0; i < buckets.Length; i++)
            {
                Bucket bucket = buckets[i];

                if (bucket.sample.Count < bucket.quota)
                {
                    throw new Exception(
                        "Not enough qualifying puzzles in move band " +
                        bucket.minMoves + "-" + bucket.maxMoves +
                        ". Needed " + bucket.quota +
                        ", found " + bucket.sample.Count + ".");
                }

                bool early = i <= 2;

                bucket.sample.Sort(delegate (Candidate a, Candidate b)
                {
                    int c = a.moves.CompareTo(b.moves);
                    if (c != 0)
                        return c;

                    if (early)
                    {
                        c = b.movablePieces.CompareTo(a.movablePieces);
                        if (c != 0)
                            return c;

                        c = a.pieces.CompareTo(b.pieces);
                        if (c != 0)
                            return c;
                    }
                    else
                    {
                        c = a.states.CompareTo(b.states);
                        if (c != 0)
                            return c;
                    }

                    c = b.empties.CompareTo(a.empties);
                    if (c != 0)
                        return c;

                    return a.sequence.CompareTo(b.sequence);
                });

                int available = bucket.sample.Count;

                for (int n = 0; n < bucket.quota; n++)
                {
                    int index = bucket.quota == 1
                        ? 0
                        : Mathf.RoundToInt((available - 1) * (n / (float)(bucket.quota - 1)));

                    campaign.Add(bucket.sample[index]);
                }
            }

            if (campaign.Count != 1000)
                throw new Exception("Builder produced " + campaign.Count + " levels instead of 1000.");

            EditorUtility.DisplayProgressBar(
                "Gridlock City",
                "Writing campaign1000.txt…",
                0.98f);

            StringBuilder output = new StringBuilder(60000);

            for (int i = 0; i < campaign.Count; i++)
            {
                Candidate c = campaign[i];
                output.Append(c.moves);
                output.Append(' ');
                output.Append(c.board);
                output.Append(' ');
                output.Append(c.states);
                output.Append('\n');
            }

            File.WriteAllText(CampaignAssetPath, output.ToString(), Encoding.UTF8);
            AssetDatabase.ImportAsset(CampaignAssetPath, ImportAssetOptions.ForceUpdate);
            AssetDatabase.Refresh();

            Candidate first = campaign[0];
            Candidate last = campaign[campaign.Count - 1];

            Debug.Log(
                "Gridlock City: rebuilt curated campaign. Level 1 = " +
                first.moves + " moves, Level 1000 = " + last.moves + " moves.");

            EditorUtility.DisplayDialog(
                "Gridlock City — Campaign Ready",
                "Success. campaign1000.txt was replaced.\n\n" +
                "Level 1: " + first.moves + " optimal moves\n" +
                "Initially movable vehicles: " + first.movablePieces + "\n" +
                "Level 1000: " + last.moves + " optimal moves\n\n" +
                "Press Play. Level 1 should now say BEGINNER, not EXTREME.",
                "OK");
        }
        catch (Exception ex)
        {
            Debug.LogException(ex);

            EditorUtility.DisplayDialog(
                "Gridlock City — Campaign Build Failed",
                ex.Message +
                "\n\nThe existing campaign file was not intentionally replaced. " +
                "Check the Console and your internet connection, then retry.",
                "OK");
        }
        finally
        {
            EditorUtility.ClearProgressBar();
        }
    }

    private static void ReservoirAdd(Bucket bucket, Candidate candidate)
    {
        int capacity = Math.Max(bucket.quota * 12, 600);
        bucket.seen++;

        if (bucket.sample.Count < capacity)
        {
            bucket.sample.Add(candidate);
            return;
        }

        int replacement = bucket.random.Next(bucket.seen);
        if (replacement < capacity)
            bucket.sample[replacement] = candidate;
    }

    private static bool TryParseLine(string line, out int moves, out string board, out int states)
    {
        moves = 0;
        board = null;
        states = 0;

        if (string.IsNullOrWhiteSpace(line))
            return false;

        string[] parts = line.Trim().Split((char[])null, StringSplitOptions.RemoveEmptyEntries);

        if (parts.Length < 3)
            return false;
        if (!int.TryParse(parts[0], out moves))
            return false;

        board = parts[1];
        if (board.Length != 36)
            return false;

        if (!int.TryParse(parts[2], out states))
            return false;

        return true;
    }

    private static int CountEmpties(string board)
    {
        int count = 0;
        for (int i = 0; i < board.Length; i++)
            if (board[i] == 'o' || board[i] == '.')
                count++;
        return count;
    }

    private static int CountPieces(string board)
    {
        bool[] seen = new bool[26];
        int count = 0;

        for (int i = 0; i < board.Length; i++)
        {
            char c = board[i];
            if (c < 'A' || c > 'Z')
                continue;

            int index = c - 'A';
            if (!seen[index])
            {
                seen[index] = true;
                count++;
            }
        }

        return count;
    }

    private static int CountMovablePieces(string board)
    {
        bool[,] occupied = new bool[6, 6];
        List<char> ids = new List<char>();

        for (int index = 0; index < board.Length; index++)
        {
            char c = board[index];
            int x = index % 6;
            int y = index / 6;

            if (c != 'o' && c != '.')
                occupied[x, y] = true;

            if (c >= 'A' && c <= 'Z' && !ids.Contains(c))
                ids.Add(c);
        }

        int movable = 0;

        for (int n = 0; n < ids.Count; n++)
        {
            char id = ids[n];
            int minX = 99;
            int maxX = -1;
            int minY = 99;
            int maxY = -1;

            for (int index = 0; index < board.Length; index++)
            {
                if (board[index] != id)
                    continue;

                int x = index % 6;
                int y = index / 6;
                minX = Math.Min(minX, x);
                maxX = Math.Max(maxX, x);
                minY = Math.Min(minY, y);
                maxY = Math.Max(maxY, y);
            }

            bool canMove = false;

            if (minY == maxY)
            {
                if (minX > 0 && !occupied[minX - 1, minY])
                    canMove = true;
                if (maxX < 5 && !occupied[maxX + 1, minY])
                    canMove = true;
            }
            else
            {
                if (minY > 0 && !occupied[minX, minY - 1])
                    canMove = true;
                if (maxY < 5 && !occupied[minX, maxY + 1])
                    canMove = true;
            }

            if (canMove)
                movable++;
        }

        return movable;
    }
}
#endif
