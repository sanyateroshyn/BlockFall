using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Sound and visual feedback for Block Fall. All sounds are synthesized at startup (no audio assets),
/// all particles come from one pooled ParticleSystem driven with Emit().
/// </summary>
public class BlockFallFeedback : MonoBehaviour
{
    [Header("Volume (gain layer)")]
    [Range(0f, 1f)] public float sfxVolume = 0.8f;
    [Range(0f, 1f)] public float ambientVolume = 0.35f;

    [Header("Feel")]
    public float hardDropShake = 0.18f;
    public float lineShakePerLine = 0.12f;
    public float lockPopScale = 1.15f;
    public float lockPopTime = 0.14f;

    const int SampleRate = 44100;

    AudioClip moveClip, rotateClip, lockClip, hardDropClip, levelUpClip, gameOverClip, ambientClip;
    AudioClip[] lineClips;
    readonly List<AudioSource> sfxSources = new List<AudioSource>();
    int nextSource;
    AudioSource ambientSource;

    ParticleSystem particles;
    Camera cam;
    Vector3 camBasePos;
    float shake;

    Material frameMaterial;
    Color frameBaseEmission = Color.black;
    float framePulse;
    Color framePulseColor;

    Text popupText;
    Text levelText;
    Coroutine popupRoutine, levelRoutine, grayRoutine;
    Material grayMaterial;

    public bool Muted { get; private set; }

    // ---------- Setup ----------

    Material particleMaterial;

    public void Init(Camera camera, Transform canvas, Font font, Material frame, Material gray, Material particleMat)
    {
        particleMaterial = particleMat;
        cam = camera;
        if (cam != null) camBasePos = cam.transform.position;
        frameMaterial = frame;
        grayMaterial = gray;

        BuildAudio();
        BuildParticles();

        popupText = MakePopup(canvas, font, new Vector2(-75, 120), 64);
        levelText = MakePopup(canvas, font, new Vector2(-75, 230), 72);
    }

    void BuildAudio()
    {
        moveClip = MakeClip("move", 0.045f, Tone(520f, 520f, 70f, 0.18f, 0f, noise: 0.08f));
        rotateClip = MakeClip("rotate", 0.08f, Tone(700f, 1050f, 35f, 0.22f, 0.3f));
        lockClip = MakeClip("lock", 0.12f, Tone(190f, 90f, 28f, 0.45f, 0.2f, noise: 0.12f));
        hardDropClip = MakeClip("hardDrop", 0.22f, Tone(260f, 45f, 14f, 0.7f, 0.25f, noise: 0.3f));

        float[] scale = { 523.25f, 659.25f, 783.99f, 1046.5f, 1318.5f };
        lineClips = new AudioClip[5];
        for (int n = 1; n <= 4; n++)
        {
            var notes = new float[Mathf.Min(n + 1, 5)];
            Array.Copy(scale, notes, notes.Length);
            lineClips[n] = MakeClip("lines" + n, 0.09f * notes.Length + 0.35f, Arpeggio(notes, 0.09f, 9f, 0.32f));
        }
        levelUpClip = MakeClip("levelUp", 0.07f * 5 + 0.5f, Arpeggio(new[] { 659.25f, 783.99f, 1046.5f, 1318.5f, 1568f }, 0.07f, 7f, 0.3f));
        gameOverClip = MakeClip("gameOver", 0.24f * 4 + 0.8f, Arpeggio(new[] { 392f, 349.23f, 311.13f, 261.63f }, 0.24f, 3.5f, 0.35f));
        ambientClip = MakeAmbient(8f);

        for (int i = 0; i < 8; i++)
        {
            var s = gameObject.AddComponent<AudioSource>();
            s.playOnAwake = false;
            s.spatialBlend = 0f;
            sfxSources.Add(s);
        }

        ambientSource = gameObject.AddComponent<AudioSource>();
        ambientSource.clip = ambientClip;
        ambientSource.loop = true;
        ambientSource.spatialBlend = 0f;
        ambientSource.volume = ambientVolume;
        ambientSource.Play();
    }

    void BuildParticles()
    {
        var go = new GameObject("FX Particles");
        go.transform.SetParent(transform, false);
        particles = go.AddComponent<ParticleSystem>();
        particles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = particles.main;
        main.loop = true;
        main.playOnAwake = false;
        main.startSpeed = 0f;
        main.startLifetime = 0.7f;
        main.gravityModifier = 1.4f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 1500;

        var emission = particles.emission;
        emission.enabled = false;
        var shape = particles.shape;
        shape.enabled = false;

        var size = particles.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1.4f, new AnimationCurve(
            new Keyframe(0f, 1f), new Keyframe(0.6f, 0.85f), new Keyframe(1f, 0f)));

        var color = particles.colorOverLifetime;
        color.enabled = true;
        var grad = new Gradient();
        grad.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 0.6f), new GradientAlphaKey(0f, 1f) });
        color.color = grad;

        var rotation = particles.rotationOverLifetime;
        rotation.enabled = true;
        rotation.z = new ParticleSystem.MinMaxCurve(-4f, 4f);

        var renderer = go.GetComponent<ParticleSystemRenderer>();
        if (particleMaterial != null)
        {
            renderer.sharedMaterial = particleMaterial;
        }
        else
        {
            var shader = Shader.Find("Sprites/Default");
            if (shader != null) renderer.sharedMaterial = new Material(shader);
        }
        renderer.renderMode = ParticleSystemRenderMode.Billboard;

        particles.Play();
    }

    static Text MakePopup(Transform canvas, Font font, Vector2 pos, int size)
    {
        var go = new GameObject("Popup", typeof(RectTransform), typeof(Text), typeof(Outline));
        go.transform.SetParent(canvas, false);
        var rt = (RectTransform)go.transform;
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = pos;
        rt.sizeDelta = new Vector2(800, 200);
        var t = go.GetComponent<Text>();
        t.font = font;
        t.fontSize = size;
        t.fontStyle = FontStyle.Bold;
        t.alignment = TextAnchor.MiddleCenter;
        t.horizontalOverflow = HorizontalWrapMode.Overflow;
        t.verticalOverflow = VerticalWrapMode.Overflow;
        t.raycastTarget = false;
        t.enabled = false;
        var o = go.GetComponent<Outline>();
        o.effectColor = new Color(0f, 0f, 0f, 0.75f);
        o.effectDistance = new Vector2(3f, -3f);
        return t;
    }

    // ---------- Events from the game ----------

    public void Move() => Play(moveClip, 0.6f, 0.06f);

    public void Rotate() => Play(rotateClip, 0.7f, 0.05f);

    public void Locked(IList<Transform> blocks, bool hardDrop)
    {
        if (!hardDrop) Play(lockClip, 0.8f, 0.05f);
        StartCoroutine(Pop(new List<Transform>(blocks)));
    }

    public void HardDrop(IList<Transform> blocks, Color color, int distance)
    {
        Play(hardDropClip, 1f, 0.04f);
        AddShake(hardDropShake * Mathf.Clamp01(0.4f + distance / 15f));

        // Dust puff under the lowest blocks.
        float minY = float.MaxValue;
        foreach (var b in blocks) minY = Mathf.Min(minY, b.position.y);
        var dust = Color.Lerp(color, Color.white, 0.5f);
        foreach (var b in blocks)
        {
            if (b.position.y > minY + 0.01f) continue;
            for (int i = 0; i < 5; i++)
            {
                Emit(b.position + new Vector3(UnityEngine.Random.Range(-0.4f, 0.4f), -0.45f, -0.5f),
                    new Vector3(UnityEngine.Random.Range(-2.5f, 2.5f), UnityEngine.Random.Range(1f, 3f), UnityEngine.Random.Range(-1f, 0f)),
                    dust, UnityEngine.Random.Range(0.22f, 0.35f), UnityEngine.Random.Range(0.3f, 0.45f));
            }
        }
    }

    /// <summary>Called for each block of a row just before it is removed.</summary>
    public void BlockCleared(Vector3 position, Color color)
    {
        var bright = Color.Lerp(color, Color.white, 0.25f);
        for (int i = 0; i < 6; i++)
        {
            Emit(position + (Vector3)(UnityEngine.Random.insideUnitCircle * 0.35f) + new Vector3(0, 0, -0.6f),
                new Vector3(UnityEngine.Random.Range(-4f, 4f), UnityEngine.Random.Range(1.5f, 6f), UnityEngine.Random.Range(-3f, -0.5f)),
                bright, UnityEngine.Random.Range(0.35f, 0.6f), UnityEngine.Random.Range(0.6f, 1.0f));
        }
    }

    public void LinesCleared(int count, int points, Color accent)
    {
        Play(lineClips[Mathf.Clamp(count, 1, 4)], 1f, 0f);
        AddShake(lineShakePerLine * count);
        PulseFrame(accent, 0.6f + 0.25f * count);

        string[] names = { "", "", "DOUBLE  ", "TRIPLE  ", "QUAD!  " };
        ShowPopup(ref popupRoutine, popupText, $"{names[Mathf.Clamp(count, 0, 4)]}+{points}", accent, 1.0f);
    }

    public void LevelUp(int level, Color[] palette, Vector3 boardTop)
    {
        Play(levelUpClip, 1f, 0f);
        PulseFrame(Color.white, 1.4f);
        for (int i = 0; i < 60; i++)
        {
            Emit(boardTop + new Vector3(UnityEngine.Random.Range(-4.5f, 4.5f), 0f, -1f),
                new Vector3(UnityEngine.Random.Range(-3f, 3f), UnityEngine.Random.Range(2f, 8f), UnityEngine.Random.Range(-2f, 0f)),
                palette[UnityEngine.Random.Range(0, palette.Length)], UnityEngine.Random.Range(0.3f, 0.5f), UnityEngine.Random.Range(1.2f, 1.8f));
        }
        ShowPopup(ref levelRoutine, levelText, $"LEVEL {level}", Color.white, 1.4f);
    }

    public void GameOver(Transform[,] grid)
    {
        Play(gameOverClip, 1f, 0f);
        AddShake(0.35f);
        if (grayRoutine != null) StopCoroutine(grayRoutine);
        grayRoutine = StartCoroutine(GrayOut(grid));
        if (ambientSource != null) StartCoroutine(FadeAmbient(ambientVolume * 0.3f, 1.5f));
    }

    public void ResetGame()
    {
        if (grayRoutine != null) StopCoroutine(grayRoutine);
        grayRoutine = null;
        if (particles != null) particles.Clear();
        if (popupText != null) popupText.enabled = false;
        if (levelText != null) levelText.enabled = false;
        if (ambientSource != null) StartCoroutine(FadeAmbient(ambientVolume, 0.5f));
    }

    public void ToggleMute()
    {
        Muted = !Muted;
        AudioListener.volume = Muted ? 0f : 1f;
    }

    // ---------- Internals ----------

    void Play(AudioClip clip, float volume, float pitchJitter)
    {
        if (clip == null || sfxSources.Count == 0) return;
        var s = sfxSources[nextSource];
        nextSource = (nextSource + 1) % sfxSources.Count;
        s.Stop();
        s.clip = clip;
        s.volume = volume * sfxVolume;
        s.pitch = 1f + UnityEngine.Random.Range(-pitchJitter, pitchJitter);
        s.Play();
    }

    void Emit(Vector3 pos, Vector3 vel, Color color, float size, float life)
    {
        var p = new ParticleSystem.EmitParams
        {
            position = pos,
            velocity = vel,
            startColor = color,
            startSize = size,
            startLifetime = life,
            rotation = UnityEngine.Random.Range(0f, 360f),
            applyShapeToPosition = false
        };
        particles.Emit(p, 1);
    }

    void AddShake(float amount) => shake = Mathf.Max(shake, amount);

    void PulseFrame(Color color, float strength)
    {
        framePulseColor = color;
        framePulse = Mathf.Max(framePulse, strength);
    }

    void LateUpdate()
    {
        float dt = Time.deltaTime;

        if (cam != null)
        {
            if (shake > 0.001f)
            {
                cam.transform.position = camBasePos + (Vector3)(UnityEngine.Random.insideUnitCircle * shake);
                shake = Mathf.MoveTowards(shake * Mathf.Exp(-dt * 6f), 0f, dt * 0.2f);
            }
            else if (shake > 0f)
            {
                shake = 0f;
                cam.transform.position = camBasePos;
            }
        }

        if (frameMaterial != null && framePulse > 0f)
        {
            framePulse = Mathf.Max(0f, framePulse - dt * 2.5f);
            frameMaterial.EnableKeyword("_EMISSION");
            frameMaterial.SetColor("_EmissionColor", frameBaseEmission + framePulseColor * (framePulse * 0.6f));
        }
    }

    IEnumerator Pop(List<Transform> blocks)
    {
        float baseScale = blocks.Count > 0 && blocks[0] != null ? blocks[0].localScale.x : 0.92f;
        float t = 0f;
        while (t < lockPopTime)
        {
            t += Time.deltaTime;
            float k = 1f - Mathf.Clamp01(t / lockPopTime);
            float s = baseScale * Mathf.Lerp(1f, lockPopScale, k * k);
            foreach (var b in blocks)
                if (b != null) b.localScale = new Vector3(s, s, baseScale);
            yield return null;
        }
        foreach (var b in blocks)
            if (b != null) b.localScale = Vector3.one * baseScale;
    }

    void ShowPopup(ref Coroutine routine, Text text, string content, Color color, float hold)
    {
        if (text == null) return;
        if (routine != null) StopCoroutine(routine);
        routine = StartCoroutine(PopupRoutine(text, content, color, hold));
    }

    static IEnumerator PopupRoutine(Text text, string content, Color color, float hold)
    {
        text.text = content;
        text.enabled = true;
        var rt = text.rectTransform;
        var basePos = rt.anchoredPosition;
        float t = 0f;
        float total = hold + 0.4f;
        while (t < total)
        {
            t += Time.deltaTime;
            float appear = Mathf.Clamp01(t / 0.18f);
            float scale = appear < 1f ? Mathf.Lerp(0.5f, 1.15f, appear) : Mathf.Lerp(1.15f, 1f, Mathf.Clamp01((t - 0.18f) / 0.12f));
            float alpha = t < hold ? 1f : 1f - Mathf.Clamp01((t - hold) / 0.4f);
            rt.localScale = Vector3.one * scale;
            rt.anchoredPosition = basePos + new Vector2(0f, t * 25f);
            text.color = new Color(color.r, color.g, color.b, alpha);
            yield return null;
        }
        rt.anchoredPosition = basePos;
        text.enabled = false;
    }

    IEnumerator GrayOut(Transform[,] grid)
    {
        int w = grid.GetLength(0), h = grid.GetLength(1);
        for (int y = 0; y < h; y++)
        {
            bool any = false;
            for (int x = 0; x < w; x++)
            {
                var b = grid[x, y];
                if (b == null) continue;
                any = true;
                b.GetComponent<Renderer>().sharedMaterial = grayMaterial;
            }
            if (any) yield return new WaitForSeconds(0.04f);
        }
        grayRoutine = null;
    }

    IEnumerator FadeAmbient(float target, float time)
    {
        float start = ambientSource.volume;
        float t = 0f;
        while (t < time)
        {
            t += Time.deltaTime;
            ambientSource.volume = Mathf.Lerp(start, target, t / time);
            yield return null;
        }
        ambientSource.volume = target;
    }

    // ---------- Synthesis ----------

    static AudioClip MakeClip(string name, float duration, Func<float, float> sample)
    {
        int n = Mathf.CeilToInt(duration * SampleRate);
        var data = new float[n];
        for (int i = 0; i < n; i++) data[i] = sample(i / (float)SampleRate);
        ApplyEdgeFades(data);
        var clip = AudioClip.Create(name, n, 1, SampleRate, false);
        clip.SetData(data, 0);
        return clip;
    }

    static void ApplyEdgeFades(float[] data)
    {
        int fade = Mathf.Min(SampleRate / 200, data.Length / 2); // 5 ms
        for (int i = 0; i < fade; i++)
        {
            float k = i / (float)fade;
            data[i] *= k;
            data[data.Length - 1 - i] *= k;
        }
    }

    /// <summary>Pitch-swept tone with exponential decay, optional 3rd harmonic and noise.</summary>
    static Func<float, float> Tone(float f0, float f1, float decay, float amp, float harmonic, float noise = 0f)
    {
        double phase = 0;
        var rng = new System.Random(f0.GetHashCode());
        float lp = 0f;
        float duration = 0.25f;
        return t =>
        {
            float f = Mathf.Lerp(f0, f1, Mathf.Clamp01(t / duration * 2f));
            phase += 2.0 * Math.PI * f / SampleRate;
            float s = (float)(Math.Sin(phase) + harmonic * Math.Sin(phase * 3.0));
            float white = (float)(rng.NextDouble() * 2.0 - 1.0);
            lp += (white - lp) * 0.25f;
            float env = Mathf.Exp(-t * decay);
            return (s * amp + lp * noise * 2f) * env;
        };
    }

    static Func<float, float> Arpeggio(float[] notes, float step, float decay, float amp)
    {
        return t =>
        {
            float s = 0f;
            for (int i = 0; i < notes.Length; i++)
            {
                float start = i * step;
                if (t < start) break;
                float lt = t - start;
                float env = Mathf.Exp(-lt * decay) * Mathf.Clamp01(lt / 0.004f);
                float w = 2f * Mathf.PI * notes[i] * lt;
                s += env * (Mathf.Sin(w) + 0.3f * Mathf.Sin(w * 2f) + 0.12f * Mathf.Sin(w * 3f));
            }
            return Mathf.Clamp(s * amp * 0.6f, -1f, 1f);
        };
    }

    static AudioClip MakeAmbient(float seconds)
    {
        int n = Mathf.CeilToInt(seconds * SampleRate);
        int xf = SampleRate; // 1 s crossfade for a seamless loop
        var raw = new float[n + xf];
        var rng = new System.Random(1234);
        float brown = 0f, lp = 0f;
        for (int i = 0; i < raw.Length; i++)
        {
            float t = i / (float)SampleRate;
            float white = (float)(rng.NextDouble() * 2.0 - 1.0);
            brown = Mathf.Clamp((brown + 0.02f * white) / 1.02f, -1f, 1f);
            lp += (brown - lp) * 0.05f;
            float swell = 0.5f + 0.5f * Mathf.Sin(2f * Mathf.PI * t / seconds);
            float drone = Mathf.Sin(2f * Mathf.PI * 55f * t) * 0.6f + Mathf.Sin(2f * Mathf.PI * 82.4f * t) * 0.3f;
            raw[i] = lp * 3.5f + drone * 0.08f * swell;
        }
        var data = new float[n];
        for (int i = 0; i < n; i++)
        {
            data[i] = raw[i];
            if (i < xf)
            {
                float k = i / (float)xf;
                data[i] = raw[i] * k + raw[n + i] * (1f - k);
            }
        }
        var clip = AudioClip.Create("ambient", n, 1, SampleRate, false);
        clip.SetData(data, 0);
        return clip;
    }
}
