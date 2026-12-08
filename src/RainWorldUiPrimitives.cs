using System;
using RWCustom;
using UnityEngine;

namespace CreatureSpawner;

/// <summary>
/// Strictly monochrome Black & White Rain World UI palette matching PauseMenu, Sandbox, and DevTools.
/// </summary>
internal static class RwPalette
{
    public static readonly Color Black = new(0f, 0f, 0f, 1f);
    public static readonly Color Charcoal = new(0.09f, 0.09f, 0.09f, 1f);
    public static readonly Color VeryDarkGrey = new(0.24f, 0.24f, 0.24f, 1f);
    public static readonly Color DarkGrey = new(0.42f, 0.42f, 0.42f, 1f);
    public static readonly Color MediumGrey = new(0.66f, 0.66f, 0.66f, 1f);
    public static readonly Color LightGrey = new(0.84f, 0.84f, 0.84f, 1f);
    public static readonly Color White = new(1f, 1f, 1f, 1f);
}

internal static class RwSound
{
    public static void Play(RainWorldGame? game, SoundID id, float vol = 0.8f, float pitch = 1f)
    {
        try
        {
            game?.manager?.menuMic?.PlaySound(id, 0f, vol, pitch);
        }
        catch
        {
            // Ignore missing sound triggers during transitions
        }
    }
}

internal static class RwIcons
{
    public static void ApplyIcon(FSprite sprite, string? spriteName, float maxBoxSize, Color tint, float alpha = 1f)
    {
        string resolved = (!string.IsNullOrEmpty(spriteName)
            && Futile.atlasManager != null
            && Futile.atlasManager.DoesContainElementWithName(spriteName))
            ? spriteName!
            : "Circle20";

        if (sprite.element == null || sprite.element.name != resolved)
        {
            sprite.SetElementByName(resolved);
        }

        Vector2 src = sprite.element != null ? sprite.element.sourceSize : new Vector2(20f, 20f);
        float maxDim = Mathf.Max(src.x, src.y, 1f);
        float scale = resolved == "Circle20"
            ? Mathf.Min(0.45f, maxBoxSize / maxDim)
            : Mathf.Min(1.0f, maxBoxSize / maxDim);

        sprite.scale = scale;
        sprite.color = tint;
        sprite.alpha = alpha;
    }

    public static string Truncate(string text, int maxChars)
    {
        if (string.IsNullOrEmpty(text) || text.Length <= maxChars) return text;
        if (maxChars <= 2) return text.Substring(0, maxChars);
        return text.Substring(0, maxChars - 2) + "..";
    }
}

/// <summary>
/// Pixel-exact native Futile replica of Rain World's Menu.RoundedRect
/// (using "pixel", "UIroundedCorner", "UIroundedCornerInside", and 0.41px sub-pixel alignment).
/// </summary>
internal sealed class RwRoundedRect
{
    private readonly FContainer _container;
    private readonly FSprite[] _fillSides = new FSprite[4];
    private readonly FSprite[] _fillCorners = new FSprite[4];
    private readonly FSprite _mainFill;
    private readonly FSprite[] _sides = new FSprite[4];
    private readonly FSprite[] _corners = new FSprite[4];
    private readonly bool _hasRoundedSprites;

    public Vector2 Pos;
    public Vector2 Size;
    public Color FillColor = RwPalette.Black;
    public float FillAlpha = 0.82f;
    public Color BorderColor = RwPalette.MediumGrey;
    public float BorderAlpha = 1f;
    public float AddSize;

    public bool IsVisible
    {
        get => _container.isVisible;
        set => _container.isVisible = value;
    }

    public RwRoundedRect(FContainer parent, Vector2 pos, Vector2 size)
    {
        Pos = pos;
        Size = size;
        _container = new FContainer();
        parent.AddChild(_container);

        _hasRoundedSprites = Futile.atlasManager != null
            && Futile.atlasManager.DoesContainElementWithName("UIroundedCorner")
            && Futile.atlasManager.DoesContainElementWithName("UIroundedCornerInside");

        string cornerSprite = _hasRoundedSprites ? "UIroundedCorner" : "pixel";
        string insideSprite = _hasRoundedSprites ? "UIroundedCornerInside" : "pixel";

        // 1. Interior fill sprites (drawn behind border)
        _mainFill = new FSprite("pixel") { anchorX = 0f, anchorY = 0f };
        _container.AddChild(_mainFill);

        for (int i = 0; i < 4; i++)
        {
            _fillSides[i] = new FSprite("pixel");
            if (i == 0 || i == 2)
            {
                _fillSides[i].scaleX = 6f;
                _fillSides[i].anchorY = 0f;
            }
            else
            {
                _fillSides[i].scaleY = 6f;
                _fillSides[i].anchorX = 0f;
            }
            _container.AddChild(_fillSides[i]);

            _fillCorners[i] = new FSprite(insideSprite);
            if (!_hasRoundedSprites)
            {
                _fillCorners[i].scaleX = 7f;
                _fillCorners[i].scaleY = 7f;
            }
            _container.AddChild(_fillCorners[i]);
        }

        if (_hasRoundedSprites)
        {
            _fillCorners[0].scaleY = -1f;
            _fillCorners[2].scaleX = -1f;
            _fillCorners[3].scaleX = -1f;
            _fillCorners[3].scaleY = -1f;
        }

        // 2. Outer 2px border sprites
        for (int i = 0; i < 4; i++)
        {
            _sides[i] = new FSprite("pixel");
            if (i == 0 || i == 2)
            {
                _sides[i].scaleX = 2f;
                _sides[i].anchorY = 0f;
            }
            else
            {
                _sides[i].scaleY = 2f;
                _sides[i].anchorX = 0f;
            }
            _container.AddChild(_sides[i]);

            _corners[i] = new FSprite(cornerSprite);
            if (!_hasRoundedSprites)
            {
                _corners[i].scaleX = 2f;
                _corners[i].scaleY = 2f;
            }
            _container.AddChild(_corners[i]);
        }

        if (_hasRoundedSprites)
        {
            _corners[0].scaleY = -1f;
            _corners[2].scaleX = -1f;
            _corners[3].scaleX = -1f;
            _corners[3].scaleY = -1f;
        }

        ApplyLayout();
    }

    public void ApplyLayout()
    {
        float halfBump = AddSize * 0.5f;
        float px = Mathf.Floor(Pos.x - halfBump) + 0.41f;
        float py = Mathf.Floor(Pos.y - halfBump) + 0.41f;
        float w = Mathf.Max(14f, Mathf.Floor(Size.x + AddSize));
        float h = Mathf.Max(14f, Mathf.Floor(Size.y + AddSize));

        // Main center fill
        _mainFill.x = px + 7f;
        _mainFill.y = py + 7f;
        _mainFill.scaleX = Mathf.Max(0f, w - 14f);
        _mainFill.scaleY = Mathf.Max(0f, h - 14f);
        _mainFill.color = FillColor;
        _mainFill.alpha = FillAlpha;

        // Fill edge strips
        _fillSides[0].x = px + 4f;
        _fillSides[0].y = py + 7f;
        _fillSides[0].scaleY = Mathf.Max(0f, h - 14f);

        _fillSides[1].x = px + 7f;
        _fillSides[1].y = py + h - 4f;
        _fillSides[1].scaleX = Mathf.Max(0f, w - 14f);

        _fillSides[2].x = px + w - 4f;
        _fillSides[2].y = py + 7f;
        _fillSides[2].scaleY = Mathf.Max(0f, h - 14f);

        _fillSides[3].x = px + 7f;
        _fillSides[3].y = py + 4f;
        _fillSides[3].scaleX = Mathf.Max(0f, w - 14f);

        // Fill corners
        _fillCorners[0].SetPosition(px + 3.5f, py + 3.5f);
        _fillCorners[1].SetPosition(px + 3.5f, py + h - 3.5f);
        _fillCorners[2].SetPosition(px + w - 3.5f, py + h - 3.5f);
        _fillCorners[3].SetPosition(px + w - 3.5f, py + 3.5f);

        for (int i = 0; i < 4; i++)
        {
            _fillSides[i].color = FillColor;
            _fillSides[i].alpha = FillAlpha;
            _fillCorners[i].color = FillColor;
            _fillCorners[i].alpha = FillAlpha;
        }

        // Border sides (2px thick)
        _sides[0].x = px + 1f;
        _sides[0].y = py + 7f;
        _sides[0].scaleY = Mathf.Max(0f, h - 14f);

        _sides[1].x = px + 7f;
        _sides[1].y = py + h - 1f;
        _sides[1].scaleX = Mathf.Max(0f, w - 14f);

        _sides[2].x = px + w - 1f;
        _sides[2].y = py + 7f;
        _sides[2].scaleY = Mathf.Max(0f, h - 14f);

        _sides[3].x = px + 7f;
        _sides[3].y = py + 1f;
        _sides[3].scaleX = Mathf.Max(0f, w - 14f);

        // Border corners
        _corners[0].SetPosition(px + 3.5f, py + 3.5f);
        _corners[1].SetPosition(px + 3.5f, py + h - 3.5f);
        _corners[2].SetPosition(px + w - 3.5f, py + h - 3.5f);
        _corners[3].SetPosition(px + w - 3.5f, py + 3.5f);

        for (int i = 0; i < 4; i++)
        {
            _sides[i].color = BorderColor;
            _sides[i].alpha = BorderAlpha;
            _corners[i].color = BorderColor;
            _corners[i].alpha = BorderAlpha;
        }
    }

    public void RemoveFromContainer()
    {
        _container.RemoveFromContainer();
    }
}

/// <summary>
/// Rain World monochrome RoundedRect button with smooth hover glow, Rain World +2px bump, and native SoundID clicks.
/// Supports inverted pure-white active toggle style (black text on white fill) for unmistakable B&W state clarity.
/// </summary>
internal sealed class RwButton
{
    private readonly FContainer _container;
    private readonly RwRoundedRect _rect;
    private readonly FLabel _label;

    public Rect Bounds;
    public bool Active;
    public bool SubtleBorder;
    public bool LeftAlign;
    public float LeftPadding = 8f;

    private bool _wasHovered;
    private float _hoverLerp;
    private float _pressFlash;

    public string Text
    {
        get => _label.text;
        set
        {
            if (_label.text != value)
                _label.text = value;
        }
    }

    public bool IsVisible
    {
        get => _container.isVisible;
        set => _container.isVisible = value;
    }

    public RwButton(FContainer parent, Rect bounds, string text, bool displayFont = false)
    {
        Bounds = bounds;
        _container = new FContainer();
        parent.AddChild(_container);

        _rect = new RwRoundedRect(_container, new Vector2(bounds.x, bounds.y), new Vector2(bounds.width, bounds.height));
        _label = new FLabel(displayFont ? Custom.GetDisplayFont() : Custom.GetFont(), text);
        _container.AddChild(_label);
        SyncVisuals(0f);
    }

    public bool Update(RainWorldGame? game, Vector2 localMouse, bool mouseDown, bool allowInteract, float dt)
    {
        if (!IsVisible)
        {
            _wasHovered = false;
            return false;
        }

        bool hovered = allowInteract && Bounds.Contains(localMouse);
        if (hovered && !_wasHovered)
        {
            RwSound.Play(game, SoundID.MENU_Button_Select_Mouse, 0.35f, 1.08f);
        }
        _wasHovered = hovered;

        bool clicked = hovered && mouseDown;
        if (clicked)
        {
            _pressFlash = 1f;
            RwSound.Play(game, SoundID.MENU_Button_Standard_Button_Pressed, 0.65f, 1.0f);
        }

        float target = hovered ? 1f : 0f;
        _hoverLerp = Mathf.MoveTowards(_hoverLerp, target, dt * 10f);
        _pressFlash = Mathf.MoveTowards(_pressFlash, 0f, dt * 6f);

        SyncVisuals(_hoverLerp);
        return clicked;
    }

    public void SyncVisuals(float hover)
    {
        _rect.Pos = new Vector2(Bounds.x, Bounds.y);
        _rect.Size = new Vector2(Bounds.width, Bounds.height);
        _rect.AddSize = hover * 1.6f + _pressFlash * 1.4f;

        if (Active)
        {
            _rect.FillColor = RwPalette.White;
            _rect.FillAlpha = 0.94f;
            _rect.BorderColor = RwPalette.White;
            _rect.BorderAlpha = 1f;
            _label.color = RwPalette.Black;
        }
        else
        {
            Color idleBorder = SubtleBorder ? RwPalette.VeryDarkGrey : RwPalette.DarkGrey;
            _rect.FillColor = Color.Lerp(RwPalette.Black, RwPalette.Charcoal, hover);
            _rect.FillAlpha = Mathf.Lerp(0.80f, 0.92f, hover);
            _rect.BorderColor = Color.Lerp(idleBorder, RwPalette.White, Mathf.Max(hover, _pressFlash));
            _rect.BorderAlpha = 1f;
            _label.color = Color.Lerp(SubtleBorder ? RwPalette.MediumGrey : RwPalette.LightGrey, RwPalette.White, hover);
        }

        _rect.ApplyLayout();

        if (LeftAlign)
        {
            _label.alignment = FLabelAlignment.Left;
            _label.SetPosition(Mathf.Floor(Bounds.x + LeftPadding) + 0.41f, Mathf.Floor(Bounds.y + Bounds.height * 0.5f) + 0.41f);
        }
        else
        {
            _label.alignment = FLabelAlignment.Center;
            _label.SetPosition(Mathf.Floor(Bounds.x + Bounds.width * 0.5f) + 0.41f, Mathf.Floor(Bounds.y + Bounds.height * 0.5f) + 0.41f);
        }
    }
}

/// <summary>
/// Native Futile monochrome text input field using Rain World's pixel font and blinking caret.
/// </summary>
internal sealed class RwTextField
{
    private readonly FContainer _container;
    private readonly RwRoundedRect _rect;
    private readonly FLabel _label;

    public Rect Bounds;
    public string Value = string.Empty;
    public string Placeholder;
    public int MaxLength;
    public bool NumericOnly;
    public bool Focused { get; private set; }

    public bool IsVisible
    {
        get => _container.isVisible;
        set
        {
            _container.isVisible = value;
            if (!value) Focused = false;
        }
    }

    public RwTextField(FContainer parent, Rect bounds, string placeholder, int maxLength = 32, bool numericOnly = false)
    {
        Bounds = bounds;
        Placeholder = placeholder;
        MaxLength = maxLength;
        NumericOnly = numericOnly;

        _container = new FContainer();
        parent.AddChild(_container);

        _rect = new RwRoundedRect(_container, new Vector2(bounds.x, bounds.y), new Vector2(bounds.width, bounds.height));
        _label = new FLabel(Custom.GetFont(), placeholder)
        {
            alignment = FLabelAlignment.Left
        };
        _container.AddChild(_label);
        SyncVisuals(false);
    }

    public void Focus() => Focused = true;
    public void Blur() => Focused = false;

    public bool Update(RainWorldGame? game, Vector2 localMouse, bool mouseDown, bool allowInteract)
    {
        if (!IsVisible)
        {
            Focused = false;
            return false;
        }

        bool hovered = allowInteract && Bounds.Contains(localMouse);
        if (mouseDown)
        {
            bool wasFocused = Focused;
            Focused = hovered;
            if (Focused && !wasFocused)
                RwSound.Play(game, SoundID.MENU_Button_Select_Mouse, 0.4f, 1.15f);
        }

        bool changed = false;
        if (Focused)
        {
            if (Input.GetKeyDown(KeyCode.Escape) || Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter))
            {
                Focused = false;
            }
            else
            {
                string typed = Input.inputString;
                if (!string.IsNullOrEmpty(typed))
                {
                    for (int i = 0; i < typed.Length; i++)
                    {
                        char c = typed[i];
                        if (c == '\b')
                        {
                            if (Value.Length > 0)
                            {
                                Value = Value.Substring(0, Value.Length - 1);
                                changed = true;
                            }
                        }
                        else if (c == '\n' || c == '\r')
                        {
                            Focused = false;
                            break;
                        }
                        else if (c >= 32 && c < 127 && Value.Length < MaxLength)
                        {
                            if (NumericOnly)
                            {
                                bool validNum = char.IsDigit(c) || (c == '-' && Value.Length == 0);
                                if (!validNum) continue;
                            }
                            Value += c;
                            changed = true;
                        }
                    }
                }
            }
        }

        SyncVisuals(hovered);
        return changed;
    }

    public void SyncVisuals(bool hovered)
    {
        _rect.Pos = new Vector2(Bounds.x, Bounds.y);
        _rect.Size = new Vector2(Bounds.width, Bounds.height);
        _rect.FillColor = RwPalette.Black;
        _rect.FillAlpha = Focused ? 0.94f : 0.84f;
        _rect.BorderColor = Focused ? RwPalette.White : (hovered ? RwPalette.MediumGrey : RwPalette.DarkGrey);
        _rect.BorderAlpha = 1f;
        _rect.ApplyLayout();

        bool blinkOn = Focused && ((int)(Time.unscaledTime * 2.4f) % 2 == 0);
        int visibleChars = Mathf.Max(6, (int)((Bounds.width - 14f) / 6.8f));

        if (string.IsNullOrEmpty(Value) && !Focused)
        {
            _label.text = RwIcons.Truncate(Placeholder, visibleChars);
            _label.color = RwPalette.DarkGrey;
        }
        else
        {
            string shown = Value.Length > visibleChars ? Value.Substring(Value.Length - visibleChars) : Value;
            _label.text = blinkOn ? shown + "_" : shown;
            _label.color = Focused ? RwPalette.White : RwPalette.LightGrey;
        }

        _label.SetPosition(Mathf.Floor(Bounds.x + 7f) + 0.41f, Mathf.Floor(Bounds.y + Bounds.height * 0.5f) + 0.41f);
    }
}
