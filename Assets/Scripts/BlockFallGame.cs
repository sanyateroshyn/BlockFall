using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// Block Fall: a falling-block puzzle built from colored cube primitives.
/// Controls: Left/Right move, Up rotate, Down soft drop, Space hard drop, R restart.
/// </summary>
public class BlockFallGame : MonoBehaviour
{
    const int Width = 10;
    const int Height = 20;
    const int SpawnRows = 4;

    static readonly Vector2Int[][] Shapes =
    {
        new[] { new Vector2Int(-1, 0), new Vector2Int(0, 0), new Vector2Int(1, 0), new Vector2Int(2, 0) },  // line
        new[] { new Vector2Int(0, 0), new Vector2Int(1, 0), new Vector2Int(0, 1), new Vector2Int(1, 1) },   // square
        new[] { new Vector2Int(-1, 0), new Vector2Int(0, 0), new Vector2Int(1, 0), new Vector2Int(0, 1) },  // tee
        new[] { new Vector2Int(-1, 0), new Vector2Int(0, 0), new Vector2Int(0, 1), new Vector2Int(1, 1) },  // step right
        new[] { new Vector2Int(-1, 1), new Vector2Int(0, 1), new Vector2Int(0, 0), new Vector2Int(1, 0) },  // step left
        new[] { new Vector2Int(-1, 1), new Vector2Int(-1, 0), new Vector2Int(0, 0), new Vector2Int(1, 0) }, // hook left
        new[] { new Vector2Int(-1, 0), new Vector2Int(0, 0), new Vector2Int(1, 0), new Vector2Int(1, 1) },  // hook right
    };

    static readonly Color[] Palette =
    {
        new Color(0.30f, 0.85f, 0.95f), // aqua
        new Color(1.00f, 0.78f, 0.25f), // amber
        new Color(0.72f, 0.45f, 0.95f), // violet
        new Color(0.45f, 0.90f, 0.45f), // lime
        new Color(1.00f, 0.40f, 0.42f), // coral
        new Color(0.35f, 0.55f, 1.00f), // blue
        new Color(1.00f, 0.58f, 0.30f), // orange
    };

    [Header("Materials (assets, so their shaders ship in builds)")]
    [SerializeField] Material blockMaterial;
    [SerializeField] Material particleMaterial;

    [SerializeField] float repeatDelay = 0.17f;
    [SerializeField] float repeatRate = 0.05f;
    [SerializeField] float softDropInterval = 0.04f;

    Transform[,] grid;
    Transform boardRoot;
    Material[] pieceMaterials;
    Material ghostMaterial;
    Material frameMaterial;
    Material backMaterial;

    readonly List<Transform> activeBlocks = new List<Transform>();
    readonly List<Transform> ghostBlocks = new List<Transform>();
    readonly List<Transform> nextBlocks = new List<Transform>();

    Vector2Int[] cells;
    Vector2Int piecePos;
    int pieceIndex;
    int nextIndex;

    float fallTimer;
    float repeatTimer;
    int score;
    int lines;
    int level;
    bool gameOver;

    Text statsText;
    Text gameOverText;
    Transform hudCanvas;
    Font hudFont;
    Material grayMaterial;
    BlockFallFeedback fx;

    void Awake()
    {
        CreateMaterials();
        SetupCamera();
        BuildBoardVisuals();
        BuildHud();

        fx = GetComponent<BlockFallFeedback>();
        if (fx == null) fx = gameObject.AddComponent<BlockFallFeedback>();
        fx.Init(Camera.main, hudCanvas, hudFont, frameMaterial, grayMaterial, particleMaterial);
    }

    void Start()
    {
        StartGame();
    }

    // ---------- Setup ----------

    void CreateMaterials()
    {
        // A material asset referenced from the scene keeps its shader variant in player builds;
        // the primitive's default material is only a fallback for the Editor.
        Material baseMat = blockMaterial;
        if (baseMat == null)
        {
            var temp = GameObject.CreatePrimitive(PrimitiveType.Cube);
            baseMat = temp.GetComponent<Renderer>().sharedMaterial;
            Destroy(temp);
        }

        pieceMaterials = new Material[Palette.Length];
        for (int i = 0; i < Palette.Length; i++)
            pieceMaterials[i] = MakeMaterial(baseMat, Palette[i], 0.12f);

        ghostMaterial = MakeMaterial(baseMat, new Color(0.16f, 0.18f, 0.26f), 0f);
        frameMaterial = MakeMaterial(baseMat, new Color(0.14f, 0.16f, 0.24f), 0f);
        backMaterial = MakeMaterial(baseMat, new Color(0.015f, 0.018f, 0.03f), 0f);
        backMaterial.SetFloat("_Smoothness", 0.1f);
        grayMaterial = MakeMaterial(baseMat, new Color(0.32f, 0.34f, 0.40f), 0f);
    }

    static Material MakeMaterial(Material baseMat, Color color, float glow)
    {
        var m = new Material(baseMat) { color = color };
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.35f);
        // Every block material uses the emission variant (black when not glowing),
        // so the build needs only the one variant the base material asset carries.
        if (m.HasProperty("_EmissionColor"))
        {
            m.EnableKeyword("_EMISSION");
            m.SetColor("_EmissionColor", color * glow);
        }
        return m;
    }

    void SetupCamera()
    {
        Camera cam = Camera.main;
        if (cam == null) return;
        cam.orthographic = false;
        cam.fieldOfView = 30f;
        cam.transform.SetPositionAndRotation(new Vector3(2.5f, 0f, -48f), Quaternion.identity);
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.03f, 0.035f, 0.06f);

        // Darker, flatter lighting so the block colours stay saturated.
        RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(0.22f, 0.23f, 0.28f);
        var sun = RenderSettings.sun != null ? RenderSettings.sun : FindAnyObjectByType<Light>();
        if (sun != null)
        {
            sun.intensity = 1.1f;
            sun.transform.rotation = Quaternion.Euler(25f, -20f, 0f);
        }
    }

    void BuildBoardVisuals()
    {
        boardRoot = new GameObject("Board").transform;
        boardRoot.SetParent(transform, false);

        var back = CreateBlock(backMaterial, boardRoot, "Back");
        back.localPosition = new Vector3(0f, 0f, 0.8f);
        back.localScale = new Vector3(Width, Height, 0.5f);

        for (int y = -1; y < Height; y++)
        {
            CreateBlock(frameMaterial, boardRoot, "Frame").localPosition = CellToWorld(-1, y);
            CreateBlock(frameMaterial, boardRoot, "Frame").localPosition = CellToWorld(Width, y);
        }
        for (int x = 0; x < Width; x++)
            CreateBlock(frameMaterial, boardRoot, "Frame").localPosition = CellToWorld(x, -1);
    }

    // ---------- Game flow ----------

    void StartGame()
    {
        if (grid != null)
        {
            foreach (var t in grid)
                if (t != null) Destroy(t.gameObject);
        }
        ClearList(activeBlocks);
        ClearList(ghostBlocks);
        ClearList(nextBlocks);

        grid = new Transform[Width, Height + SpawnRows];
        score = 0;
        lines = 0;
        level = 1;
        gameOver = false;
        if (fx != null) fx.ResetGame();
        nextIndex = Random.Range(0, Shapes.Length);
        SpawnPiece();
    }

    void SpawnPiece()
    {
        pieceIndex = nextIndex;
        nextIndex = Random.Range(0, Shapes.Length);

        cells = (Vector2Int[])Shapes[pieceIndex].Clone();
        piecePos = new Vector2Int(Width / 2 - 1, Height);
        fallTimer = 0f;

        ClearList(activeBlocks);
        ClearList(ghostBlocks);
        for (int i = 0; i < cells.Length; i++)
        {
            activeBlocks.Add(CreateBlock(pieceMaterials[pieceIndex], transform, "Block"));
            var ghost = CreateBlock(ghostMaterial, transform, "Ghost");
            ghost.localScale = new Vector3(0.9f, 0.9f, 0.15f);
            ghostBlocks.Add(ghost);
        }

        BuildNextPreview();

        if (!IsValid(cells, piecePos))
        {
            gameOver = true;
            ClearList(ghostBlocks);
            fx.GameOver(grid);
        }
        UpdatePieceVisuals();
    }

    void Update()
    {
        var kb = Keyboard.current;
        if (kb == null) return;

        if (kb.mKey.wasPressedThisFrame) fx.ToggleMute();

        if (gameOver)
        {
            if (kb.rKey.wasPressedThisFrame || kb.enterKey.wasPressedThisFrame) StartGame();
            return;
        }

        if (kb.rKey.wasPressedThisFrame)
        {
            StartGame();
            return;
        }

        HandleHorizontal(kb);

        if (kb.upArrowKey.wasPressedThisFrame) TryRotate();

        if (kb.spaceKey.wasPressedThisFrame)
        {
            int dropped = 0;
            while (TryMove(Vector2Int.down)) dropped++;
            score += dropped * 2;
            fx.HardDrop(activeBlocks, Palette[pieceIndex], dropped);
            LockPiece(true);
            return;
        }

        float interval = FallInterval();
        if (kb.downArrowKey.isPressed) interval = Mathf.Min(interval, softDropInterval);

        fallTimer += Time.deltaTime;
        if (fallTimer >= interval)
        {
            fallTimer = 0f;
            if (TryMove(Vector2Int.down))
            {
                if (kb.downArrowKey.isPressed) score += 1;
            }
            else
            {
                LockPiece();
            }
        }
    }

    void HandleHorizontal(Keyboard kb)
    {
        int dir = 0;
        if (kb.leftArrowKey.wasPressedThisFrame) { Shift(-1); repeatTimer = repeatDelay; return; }
        if (kb.rightArrowKey.wasPressedThisFrame) { Shift(1); repeatTimer = repeatDelay; return; }
        if (kb.leftArrowKey.isPressed) dir = -1;
        else if (kb.rightArrowKey.isPressed) dir = 1;
        if (dir == 0) return;

        repeatTimer -= Time.deltaTime;
        if (repeatTimer <= 0f)
        {
            Shift(dir);
            repeatTimer = repeatRate;
        }
    }

    void Shift(int dir)
    {
        if (TryMove(new Vector2Int(dir, 0))) fx.Move();
    }

    float FallInterval() => Mathf.Max(0.08f, 0.8f - (level - 1) * 0.07f);

    bool TryMove(Vector2Int delta)
    {
        if (!IsValid(cells, piecePos + delta)) return false;
        piecePos += delta;
        UpdatePieceVisuals();
        return true;
    }

    void TryRotate()
    {
        if (pieceIndex == 1) return; // the square doesn't rotate

        var rotated = new Vector2Int[cells.Length];
        for (int i = 0; i < cells.Length; i++)
            rotated[i] = new Vector2Int(-cells[i].y, cells[i].x);

        int[] kicks = { 0, 1, -1, 2, -2 };
        foreach (int k in kicks)
        {
            var pos = piecePos + new Vector2Int(k, 0);
            if (IsValid(rotated, pos))
            {
                cells = rotated;
                piecePos = pos;
                UpdatePieceVisuals();
                fx.Rotate();
                return;
            }
        }
    }

    bool IsValid(Vector2Int[] shape, Vector2Int pos)
    {
        foreach (var c in shape)
        {
            int x = c.x + pos.x;
            int y = c.y + pos.y;
            if (x < 0 || x >= Width || y < 0 || y >= Height + SpawnRows) return false;
            if (grid[x, y] != null) return false;
        }
        return true;
    }

    void LockPiece(bool hardDrop = false)
    {
        bool aboveTop = false;
        for (int i = 0; i < cells.Length; i++)
        {
            var p = cells[i] + piecePos;
            grid[p.x, p.y] = activeBlocks[i];
            if (p.y >= Height) aboveTop = true;
        }
        fx.Locked(activeBlocks, hardDrop);
        activeBlocks.Clear();
        ClearList(ghostBlocks);

        int cleared = ClearFullLines();
        if (cleared > 0)
        {
            int[] points = { 0, 100, 250, 450, 700 };
            int gained = points[cleared] * level;
            int oldLevel = level;
            score += gained;
            lines += cleared;
            level = 1 + lines / 10;
            fx.LinesCleared(cleared, gained, Palette[pieceIndex]);
            if (level > oldLevel)
                fx.LevelUp(level, Palette, transform.TransformPoint(CellToWorld(Width / 2, Height - 1)));
        }

        if (aboveTop)
        {
            gameOver = true;
            fx.GameOver(grid);
            return;
        }
        SpawnPiece();
    }

    int ClearFullLines()
    {
        int cleared = 0;
        for (int y = 0; y < Height + SpawnRows; y++)
        {
            if (!IsRowFull(y)) continue;

            for (int x = 0; x < Width; x++)
            {
                fx.BlockCleared(grid[x, y].position, grid[x, y].GetComponent<Renderer>().sharedMaterial.color);
                Destroy(grid[x, y].gameObject);
                grid[x, y] = null;
            }
            for (int yy = y + 1; yy < Height + SpawnRows; yy++)
            {
                for (int x = 0; x < Width; x++)
                {
                    grid[x, yy - 1] = grid[x, yy];
                    grid[x, yy] = null;
                    if (grid[x, yy - 1] != null)
                        grid[x, yy - 1].localPosition = CellToWorld(x, yy - 1);
                }
            }
            cleared++;
            y--; // re-check the same row after shifting
        }
        return cleared;
    }

    bool IsRowFull(int y)
    {
        for (int x = 0; x < Width; x++)
            if (grid[x, y] == null) return false;
        return true;
    }

    // ---------- Visuals ----------

    void UpdatePieceVisuals()
    {
        for (int i = 0; i < activeBlocks.Count; i++)
        {
            var p = cells[i] + piecePos;
            activeBlocks[i].localPosition = CellToWorld(p.x, p.y);
            activeBlocks[i].gameObject.SetActive(p.y < Height);
        }

        if (ghostBlocks.Count == 0) return;
        var ghostPos = piecePos;
        while (IsValid(cells, ghostPos + Vector2Int.down)) ghostPos += Vector2Int.down;
        for (int i = 0; i < ghostBlocks.Count; i++)
        {
            var p = cells[i] + ghostPos;
            ghostBlocks[i].localPosition = CellToWorld(p.x, p.y) + new Vector3(0f, 0f, 0.4f);
            ghostBlocks[i].gameObject.SetActive(p.y < Height && ghostPos != piecePos);
        }
    }

    void BuildNextPreview()
    {
        ClearList(nextBlocks);
        var origin = new Vector3(Width / 2f + 4f, Height / 2f - 4f, 0f);
        foreach (var c in Shapes[nextIndex])
        {
            var b = CreateBlock(pieceMaterials[nextIndex], transform, "Next");
            b.localPosition = origin + new Vector3(c.x, c.y, 0f);
            nextBlocks.Add(b);
        }
    }

    static Vector3 CellToWorld(int x, int y) =>
        new Vector3(x - (Width - 1) / 2f, y - (Height - 1) / 2f, 0f);

    static Transform CreateBlock(Material mat, Transform parent, string name)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = name;
        Destroy(go.GetComponent<Collider>());
        go.GetComponent<Renderer>().sharedMaterial = mat;
        go.transform.SetParent(parent, false);
        go.transform.localScale = Vector3.one * 0.92f;
        return go.transform;
    }

    static void ClearList(List<Transform> list)
    {
        foreach (var t in list)
            if (t != null) Destroy(t.gameObject);
        list.Clear();
    }

    // ---------- HUD ----------

    void BuildHud()
    {
        var canvasGo = new GameObject("HUD", typeof(Canvas), typeof(CanvasScaler));
        canvasGo.transform.SetParent(transform, false);
        canvasGo.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
        var scaler = canvasGo.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight = 1f;

        var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        hudCanvas = canvasGo.transform;
        hudFont = font;
        var main = new Color(0.88f, 0.91f, 0.97f);
        var dim = new Color(0.55f, 0.60f, 0.70f);

        // Column to the right of the board, positioned relative to screen centre.
        MakeText(canvasGo.transform, font, "NEXT", 40, main, new Vector2(330, 420), TextAnchor.MiddleLeft);
        statsText = MakeText(canvasGo.transform, font, "", 40, main, new Vector2(330, 40), TextAnchor.UpperLeft);
        statsText.lineSpacing = 1.3f;
        var help = MakeText(canvasGo.transform, font,
            "Left / Right   move\nUp   rotate\nDown   soft drop\nSpace   hard drop\nR   restart\nM   mute",
            26, dim, new Vector2(330, -220), TextAnchor.UpperLeft);
        help.lineSpacing = 1.3f;

        gameOverText = MakeText(canvasGo.transform, font, "GAME OVER\n<size=36>Press R or Enter to play again</size>",
            80, Color.white, new Vector2(0, 0), TextAnchor.MiddleCenter);
        gameOverText.fontStyle = FontStyle.Bold;
        gameOverText.rectTransform.sizeDelta = new Vector2(1400, 300);
        var shadow = gameOverText.gameObject.AddComponent<Outline>();
        shadow.effectColor = new Color(0, 0, 0, 0.8f);
        shadow.effectDistance = new Vector2(3, -3);
        gameOverText.enabled = false;
    }

    static Text MakeText(Transform parent, Font font, string content, int size, Color color, Vector2 pos, TextAnchor align)
    {
        var go = new GameObject("Text", typeof(RectTransform), typeof(Text));
        go.transform.SetParent(parent, false);
        var rt = (RectTransform)go.transform;
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = align == TextAnchor.MiddleCenter ? new Vector2(0.5f, 0.5f) : new Vector2(0f, align == TextAnchor.UpperLeft ? 1f : 0.5f);
        rt.anchoredPosition = pos;
        rt.sizeDelta = new Vector2(600, 400);
        var t = go.GetComponent<Text>();
        t.font = font;
        t.text = content;
        t.fontSize = size;
        t.color = color;
        t.alignment = align;
        t.supportRichText = true;
        t.horizontalOverflow = HorizontalWrapMode.Overflow;
        t.verticalOverflow = VerticalWrapMode.Overflow;
        t.raycastTarget = false;
        return t;
    }

    void LateUpdate()
    {
        if (statsText == null) return;
        statsText.text = $"Score   {score}\nLines   {lines}\nLevel   {level}";
        gameOverText.enabled = gameOver;
    }
}
