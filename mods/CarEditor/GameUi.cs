using System;
using System.Collections.Generic;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace CarEditor
{
    /// The panel in the game's own look: a paper card from the Save/Load screen (its index-card sprite cut above the blue
    /// rule, with the same rounded edge at the bottom), the game's buttons (the Save/Load screen's Back button), its text
    /// field (the save name) for typed values, the Settings screen's slider, and the game's fonts and colours. On a
    /// canvas of its own, in the top right corner, a third of the screen wide and only as tall as its rows need.
    internal static class GameUi
    {
        private static readonly Color Paper = new Color32(0xFF, 0xF3, 0xD0, 0xFF), Ink = new Color32(0x28, 0x28, 0x28, 0xFF),
            Body = new Color32(0x3C, 0x3C, 0x3C, 0xFF), Faded = new Color32(0x6E, 0x66, 0x50, 0xFF),
            Grey = new Color32(0x82, 0x82, 0x82, 0xFF), Green = new Color32(0x4F, 0xB8, 0x1E, 0xFF), Orange = new Color32(0xFF, 0x64, 0x00, 0xFF),
            FaceOn = new Color32(0xC9, 0xBC, 0x86, 0xFF);

        // sizes on a 1080-high screen
        private const float CardW = 600f, Pad = 22f, Bar = 18f, RowW = CardW - 2f * Pad - Bar - 8f;
        private const float Top = 150f, Bottom = 86f, Margin = 20f;

        private static GameObject _canvas, _cardGo, _noticeGo;
        private static Button _buttonTemplate; private static Slider _sliderTemplate; private static TMP_InputField _fieldTemplate;
        private static Sprite _paper; private static TextMeshProUGUI _style;
        private static RectTransform _card, _rows, _list; private static ScrollRect _scroll;
        private static TextMeshProUGUI _title, _warn, _noticeText;
        private static readonly List<Button> _tabs = new List<Button>();
        private static readonly List<Action> _updaters = new List<Action>();
        private static readonly List<TMP_InputField> _fields = new List<TMP_InputField>();
        private static string _sig; private static carscript _builtFor; private static Panel.Tab _builtTab;
        private static bool _updating, _on;
        private static float _noticeUntil;

        internal static bool Shown => _cardGo != null && _cardGo.activeSelf;

        /// Typing in one of the panel's number fields: the game takes no keys (its own check for its text fields).
        internal static bool Typing
        {
            get { if (!Shown) return false; foreach (var f in _fields) if (f != null && f.isFocused) return true; return false; }
        }

        // ------------------------------------------------------------------ the game's pieces

        private static bool Templates()
        {
            if (_buttonTemplate != null && _sliderTemplate != null && _fieldTemplate != null && _paper != null && _style != null) return true;
            var mh = menuhandler.s;
            if (mh == null || mh.SaveLoadObject == null) return false;
            var save = mh.SaveLoadObject.transform;
            _buttonTemplate = save.Find("ButtonBack")?.GetComponent<Button>();
            _fieldTemplate = save.Find("TMP_IF_SaveName")?.GetComponent<TMP_InputField>();
            var card = save.Find("InfoBackGround")?.GetComponent<Image>();
            _style = save.Find("InfoBackGround/Text (1)")?.GetComponent<TextMeshProUGUI>() ?? save.GetComponentInChildren<TextMeshProUGUI>(true);
            _sliderTemplate = mh.SlMouseSens != null ? mh.SlMouseSens : mh.SlidThrowForce;
            _paper = card != null ? CardTop(card.sprite) : null;
            return _buttonTemplate != null && _sliderTemplate != null && _fieldTemplate != null && _paper != null && _style != null;
        }

        /// The Save/Load screen's index card above its blue rule, sliced so it stretches to any size (rounded at the top).
        private static Sprite CardTop(Sprite card)
        {
            if (card == null || card.texture == null) return card;
            var r = card.rect;
            float h = Mathf.Min(r.height, 84f * r.height / 512f);
            var cut = Sprite.Create(card.texture, new Rect(r.x, r.yMax - h, r.width, h), new Vector2(.5f, .5f), card.pixelsPerUnit, 0,
                SpriteMeshType.FullRect, new Vector4(20f, 0f, 19f, 20f * r.height / 512f));
            cut.name = "CarEditorCard";
            return cut;
        }

        /// The game's own scripts off a copied piece (its language text would put "Back" on every button); the UI's stay.
        private static void Quiet(GameObject go)
        {
            foreach (var c in go.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (c == null) continue;
                string ns = c.GetType().Namespace ?? "";
                if (!ns.StartsWith("UnityEngine", StringComparison.Ordinal) && !ns.StartsWith("TMPro", StringComparison.Ordinal)) UnityEngine.Object.DestroyImmediate(c);
            }
        }

        /// The card: its top piece (rounded at the top, square at the bottom) down to just above the bottom, and the same
        /// piece upside down along the bottom: rounded at both ends.
        private static void PaperCard(RectTransform r)
        {
            float cap = 44f;
            var body = (RectTransform)new GameObject("Paper", typeof(RectTransform), typeof(Image)).transform; body.SetParent(r, false); body.SetAsFirstSibling();
            body.anchorMin = Vector2.zero; body.anchorMax = Vector2.one; body.offsetMin = new Vector2(0f, cap * .5f); body.offsetMax = Vector2.zero;
            var bi = body.GetComponent<Image>(); bi.sprite = _paper; bi.type = Image.Type.Sliced; bi.color = Paper; bi.raycastTarget = true;
            var foot = (RectTransform)new GameObject("PaperBottom", typeof(RectTransform), typeof(Image)).transform; foot.SetParent(r, false); foot.SetSiblingIndex(1);
            foot.anchorMin = new Vector2(0f, 0f); foot.anchorMax = new Vector2(1f, 0f); foot.pivot = new Vector2(.5f, .5f);
            foot.sizeDelta = new Vector2(0f, cap); foot.anchoredPosition = new Vector2(0f, cap * .5f); foot.localScale = new Vector3(1f, -1f, 1f);
            var fi = foot.GetComponent<Image>(); fi.sprite = _paper; fi.type = Image.Type.Sliced; fi.color = Paper; fi.raycastTarget = true;
        }

        // ------------------------------------------------------------------ the card

        private static bool Build()
        {
            if (_canvas != null && _buttonTemplate != null) return true;
            if (!Templates()) return false;
            if (EventSystem.current == null) new GameObject("CarEditorEvents", typeof(EventSystem), typeof(StandaloneInputModule));
            _canvas = new GameObject("CarEditorCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            var cv = _canvas.GetComponent<Canvas>(); cv.renderMode = RenderMode.ScreenSpaceOverlay; cv.sortingOrder = 60;
            var sc = _canvas.GetComponent<CanvasScaler>(); sc.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            sc.referenceResolution = new Vector2(1920f, 1080f) / Mathf.Clamp(Plugin.UiScale.Value, 0.5f, 3f);
            sc.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight; sc.matchWidthOrHeight = 1f;

            // the card, in the top right corner; its height follows its rows (Fit)
            _cardGo = new GameObject("Card", typeof(RectTransform));
            _card = (RectTransform)_cardGo.transform; _card.SetParent(_canvas.transform, false);
            _card.anchorMin = _card.anchorMax = _card.pivot = new Vector2(1f, 1f);
            _card.sizeDelta = new Vector2(CardW, 600f); _card.anchoredPosition = new Vector2(-Margin, -Margin);
            PaperCard(_card);

            _title = Text(_card, 32f, Ink, TextAlignmentOptions.MidlineLeft); Band(_title.rectTransform, Pad, Pad, 16f, 44f); _title.fontStyle = FontStyles.Bold;
            _title.enableAutoSizing = true; _title.fontSizeMin = 20f; _title.fontSizeMax = 32f;
            _warn = Text(_card, 20f, Orange, TextAlignmentOptions.MidlineLeft); Band(_warn.rectTransform, Pad, Pad, 58f, 26f); _warn.fontStyle = FontStyles.Bold;
            _warn.enableAutoSizing = true; _warn.fontSizeMin = 14f; _warn.fontSizeMax = 20f;
            _tabs.Clear();
            float tw = (CardW - 2f * Pad - 3f * 8f) / 4f;
            for (int i = 0; i < Tabs.Names.Length; i++)
            {
                var tab = (Panel.Tab)i;
                var b = NewButton(_card, Tabs.Names[i], Grey, 26f, () => { Panel.Current = tab; });
                Place((RectTransform)b.transform, Pad + i * (tw + 8f), 88f, tw, 54f);
                _tabs.Add(b);
            }

            // the rows: a scrolling column with the game's button face as the scrollbar's handle
            _list = (RectTransform)new GameObject("List", typeof(RectTransform)).transform; _list.SetParent(_card, false);
            _list.anchorMin = Vector2.zero; _list.anchorMax = Vector2.one; _list.offsetMin = new Vector2(Pad, Bottom); _list.offsetMax = new Vector2(-Pad, -Top);
            var viewport = (RectTransform)new GameObject("Viewport", typeof(RectTransform), typeof(Image), typeof(RectMask2D)).transform;
            viewport.SetParent(_list, false); viewport.anchorMin = Vector2.zero; viewport.anchorMax = Vector2.one; viewport.offsetMin = Vector2.zero; viewport.offsetMax = new Vector2(-Bar - 8f, 0f);
            viewport.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.001f);
            _rows = (RectTransform)new GameObject("Rows", typeof(RectTransform)).transform; _rows.SetParent(viewport, false);
            _rows.anchorMin = new Vector2(0f, 1f); _rows.anchorMax = new Vector2(1f, 1f); _rows.pivot = new Vector2(.5f, 1f); _rows.offsetMin = _rows.offsetMax = Vector2.zero;
            var col = _rows.gameObject.AddComponent<VerticalLayoutGroup>(); col.spacing = 4f;
            col.childControlWidth = true; col.childControlHeight = true; col.childForceExpandWidth = true; col.childForceExpandHeight = false;
            _rows.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            _scroll = _list.gameObject.AddComponent<ScrollRect>(); _scroll.viewport = viewport; _scroll.content = _rows; _scroll.horizontal = false;
            _scroll.movementType = ScrollRect.MovementType.Clamped; _scroll.scrollSensitivity = 40f; _scroll.inertia = false;
            var bar = (RectTransform)new GameObject("Scrollbar", typeof(RectTransform), typeof(Image), typeof(Scrollbar)).transform; bar.SetParent(_list, false);
            bar.anchorMin = new Vector2(1f, 0f); bar.anchorMax = new Vector2(1f, 1f); bar.pivot = new Vector2(1f, .5f); bar.sizeDelta = new Vector2(Bar, 0f);
            bar.GetComponent<Image>().color = new Color(0f, 0f, 0f, .18f);
            var area = (RectTransform)new GameObject("Sliding Area", typeof(RectTransform)).transform; area.SetParent(bar, false);
            area.anchorMin = Vector2.zero; area.anchorMax = Vector2.one; area.offsetMin = area.offsetMax = Vector2.zero;
            var handle = (RectTransform)new GameObject("Handle", typeof(RectTransform), typeof(Image)).transform; handle.SetParent(area, false);
            handle.offsetMin = handle.offsetMax = Vector2.zero;
            var hImg = handle.GetComponent<Image>(); hImg.sprite = _buttonTemplate.GetComponent<Image>().sprite; hImg.type = Image.Type.Sliced;
            var sb = bar.GetComponent<Scrollbar>(); sb.handleRect = handle; sb.targetGraphic = hImg; sb.direction = Scrollbar.Direction.BottomToTop;
            _scroll.verticalScrollbar = sb; _scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;

            // Close where the game has Back
            var close = NewButton(_card, "Close (" + Plugin.OpenKey.Value + ")", Grey, 30f, Panel.Close);
            var cr = (RectTransform)close.transform; cr.anchorMin = cr.anchorMax = cr.pivot = Vector2.zero; cr.anchoredPosition = new Vector2(Pad, 20f); cr.sizeDelta = new Vector2(190f, 56f);

            // the notice ("look at a car"): a small card at the bottom
            _noticeGo = new GameObject("Notice", typeof(RectTransform));
            var nr = (RectTransform)_noticeGo.transform; nr.SetParent(_canvas.transform, false);
            nr.anchorMin = nr.anchorMax = nr.pivot = new Vector2(.5f, 0f); nr.anchoredPosition = new Vector2(0f, 180f); nr.sizeDelta = new Vector2(760f, 96f);
            PaperCard(nr);
            foreach (var img in _noticeGo.GetComponentsInChildren<Image>()) img.raycastTarget = false;
            _noticeText = Text(nr, 28f, Ink, TextAlignmentOptions.Center); Stretch(_noticeText.rectTransform, 26f, 12f); _noticeText.enableWordWrapping = true; _noticeText.fontStyle = FontStyles.Bold;
            _noticeGo.SetActive(false);

            _cardGo.SetActive(false);
            _sig = null;
            Plugin.Log.LogInfo("Car Editor: panel built from the game's own pieces");
            return true;
        }

        /// The card as tall as its rows need, up to the screen's height less the margins.
        private static void Fit()
        {
            LayoutRebuilder.ForceRebuildLayoutImmediate(_rows);
            var canvas = (RectTransform)_canvas.transform;
            float max = canvas.rect.height - 2f * Margin;
            float want = Top + _rows.rect.height + Bottom + 6f;
            _card.sizeDelta = new Vector2(CardW, Mathf.Clamp(want, 360f, Mathf.Max(360f, max)));
        }

        // ------------------------------------------------------------------ showing

        /// The panel for the car, in the game's look; false when the game's pieces aren't there (the plain panel then).
        internal static bool Show(carscript car)
        {
            try
            {
                if (!Build()) return false;
                _cardGo.SetActive(true);
                _sig = null;
                return true;
            }
            catch (Exception e) { Plugin.Fault("game-style panel", e); Diag._drawFault = true; Hide(); return false; }
        }

        internal static void Hide() { if (_cardGo != null) _cardGo.SetActive(false); }

        internal static void Notice(string text)
        {
            try
            {
                if (!Build()) return;
                _noticeText.text = text; _noticeGo.SetActive(true); _noticeUntil = Time.realtimeSinceStartup + 4f;
            }
            catch (Exception e) { Plugin.Fault("notice", e); }
        }

        /// Every frame: the notice's time; while open, the rows built again when the tab's shape changed, then every
        /// row's value, state and buttons read again.
        internal static void Tick(carscript car, bool open)
        {
            if (_noticeGo != null && _noticeGo.activeSelf && Time.realtimeSinceStartup > _noticeUntil) _noticeGo.SetActive(false);
            if (!open || !Shown || car == null) return;
            try
            {
                string why = Revamp.WhyNot(car);
                _on = why == null;
                _title.text = "Car Editor: " + Esc(Panel.Name(car));
                _warn.text = Esc(why ?? "");
                for (int i = 0; i < _tabs.Count; i++) Tab(_tabs[i], (int)Panel.Current == i);
                string sig = Panel.Current + "|" + car.GetInstanceID() + "|" + Tabs.Signature(Panel.Current, car);
                if (sig != _sig || _builtFor != car || _builtTab != Panel.Current)
                {
                    bool keepScroll = _builtFor == car && _builtTab == Panel.Current;
                    float at = _scroll.verticalNormalizedPosition;
                    Rows(Tabs.Build(Panel.Current, car));
                    _sig = sig; _builtFor = car; _builtTab = Panel.Current;
                    _updating = true;
                    try { foreach (var u in _updaters) u(); } finally { _updating = false; }
                    Fit();
                    Canvas.ForceUpdateCanvases();
                    _scroll.verticalNormalizedPosition = keepScroll ? at : 1f;
                }
                _updating = true;
                try { foreach (var u in _updaters) u(); }
                finally { _updating = false; }
            }
            catch (Exception e) { Plugin.Fault("game-style panel", e); Diag._drawFault = true; }
        }

        /// The open panel drawn by `cam` too (an overlay canvas is in no camera's picture): the test's screenshots.
        internal static void RenderWith(Camera cam, Action render)
        {
            var cv = _canvas != null ? _canvas.GetComponent<Canvas>() : null;
            if (cv == null || !Shown) { render(); return; }
            cv.renderMode = RenderMode.ScreenSpaceCamera; cv.worldCamera = cam; cv.planeDistance = cam.nearClipPlane + 0.05f;
            Canvas.ForceUpdateCanvases();
            try { render(); }
            finally { cv.renderMode = RenderMode.ScreenSpaceOverlay; cv.worldCamera = null; }
        }

        /// The test: a number typed into a row's field, as a player types it and presses Enter.
        internal static bool TypeInto(string label, string text)
        {
            foreach (var f in _fields)
            {
                if (f == null || f.transform.parent == null || f.transform.parent.name != "Row " + label) continue;
                f.text = text; f.onEndEdit.Invoke(text);
                return true;
            }
            return false;
        }

        // ------------------------------------------------------------------ rows

        private static void Rows(List<Item> items)
        {
            foreach (Transform c in _rows) UnityEngine.Object.Destroy(c.gameObject);
            _rows.DetachChildren();
            _updaters.Clear(); _fields.Clear();
            foreach (var it in items)
            {
                switch (it)
                {
                    case HeadItem h: Head(h); break;
                    case TextItem t: Line(t); break;
                    case SlideItem s: Slide(s); break;
                    case FlagsItem f: Flags(f); break;
                    case ButtonsItem b: Buttons(b); break;
                }
            }
        }

        private static RectTransform Row(float h, string name = "Row")
        {
            var r = (RectTransform)new GameObject(name, typeof(RectTransform), typeof(LayoutElement)).transform;
            r.SetParent(_rows, false);
            var le = r.GetComponent<LayoutElement>(); le.preferredHeight = h; le.minHeight = h;
            return r;
        }

        private static void Head(HeadItem h)
        {
            var r = Row(46f);
            var t = Text(r, 26f, Ink, TextAlignmentOptions.BottomLeft); t.fontStyle = FontStyles.Bold; t.text = Esc(h.Text);
            Place(t.rectTransform, 0f, 0f, RowW - 100f, 42f);
            if (h.Stock == null) return;
            var b = NewButton(r, h.StockLabel, Grey, 20f, () => { if (_on) h.Stock(); });
            Place((RectTransform)b.transform, RowW - 100f, 6f, 100f, 38f);
            _updaters.Add(() => { bool show = h.StockOn?.Invoke() ?? true; if (b.gameObject.activeSelf != show) b.gameObject.SetActive(show); Enable(b, _on); });
        }

        private static void Line(TextItem t)
        {
            var x = Text(_rows, t.Warn ? 20f : 22f, t.Warn ? Orange : Body, TextAlignmentOptions.TopLeft);
            x.enableWordWrapping = true; x.overflowMode = TextOverflowModes.Overflow; x.fontStyle = FontStyles.Bold;
            string last = null;
            _updaters.Add(() => { string s = t.Text(); if (s == last) return; last = s; x.text = Esc(s); x.gameObject.SetActive(s.Length > 0); });
        }

        // label 138 | - 32 | slider 116 | + 32 | number 74 | unit 36 | Stock 58, with 4-6 px between
        private static void Slide(SlideItem s)
        {
            var r = Row(40f, "Row " + s.Label);
            var label = Text(r, 21f, Body, TextAlignmentOptions.MidlineLeft); label.text = Esc(s.Label); label.enableAutoSizing = true; label.fontSizeMin = 14f; label.fontSizeMax = 21f;
            Place(label.rectTransform, 0f, 0f, 138f, 40f);
            var minus = NewButton(r, "-", Grey, 26f, () => { if (_on) s.Set(s.Get() - s.Step); }); Fixed(minus, 28f);
            Place((RectTransform)minus.transform, 142f, 4f, 32f, 32f);
            var sl = UnityEngine.Object.Instantiate(_sliderTemplate.gameObject, r, false).GetComponent<Slider>();
            sl.name = "Slider"; Quiet(sl.gameObject);
            sl.gameObject.SetActive(true);   // the Settings screen (and so its slider) is closed while the game runs
            foreach (var tx in sl.GetComponentsInChildren<TMP_Text>(true)) tx.gameObject.SetActive(false);   // the setting's own name and number
            foreach (var tx in sl.GetComponentsInChildren<Text>(true)) tx.gameObject.SetActive(false);
            sl.onValueChanged = new Slider.SliderEvent(); sl.wholeNumbers = false; sl.direction = Slider.Direction.LeftToRight;
            sl.minValue = s.Min; sl.maxValue = s.Max;
            Place((RectTransform)sl.transform, 178f, 10f, 116f, 20f);
            sl.onValueChanged.AddListener(v => { if (_updating || !_on) return; float snapped = Mathf.Round(v * s.Snap) / s.Snap; if (Mathf.Abs(snapped - s.Get()) > 1e-6f) s.Set(snapped); });
            var plus = NewButton(r, "+", Grey, 26f, () => { if (_on) s.Set(s.Get() + s.Step); }); Fixed(plus, 28f);
            Place((RectTransform)plus.transform, 298f, 4f, 32f, 32f);
            var field = NewField(r, s);
            Place((RectTransform)field.transform, 336f, 3f, 88f, 34f);
            var unit = Text(r, 18f, Faded, TextAlignmentOptions.MidlineLeft); unit.text = Esc(s.Unit); unit.fontStyle = FontStyles.Bold;
            Place(unit.rectTransform, 428f, 0f, 38f, 40f);
            Button stock = null;
            if (s.Reset != null) { stock = NewButton(r, "Stock", Grey, 17f, () => { if (_on) s.Reset(); }); Place((RectTransform)stock.transform, RowW - 58f, 5f, 58f, 30f); }
            float lastV = float.NaN;
            _updaters.Add(() =>
            {
                float v = s.Get();
                if (v < sl.minValue) sl.minValue = v; if (v > sl.maxValue) sl.maxValue = v;
                if (v != lastV) { sl.SetValueWithoutNotify(v); lastV = v; if (!field.isFocused) field.SetTextWithoutNotify(s.Number(v)); }
                sl.interactable = _on; Enable(minus, _on); Enable(plus, _on); field.interactable = _on;
                // Stock only where the value isn't stock
                if (stock != null) { bool show = s.Changed?.Invoke() ?? true; if (stock.gameObject.activeSelf != show) stock.gameObject.SetActive(show); Enable(stock, _on); }
            });
        }

        /// The Save/Load screen's name field, holding a number: typed over and Enter (or clicking away) sets it.
        private static TMP_InputField NewField(Transform parent, SlideItem s)
        {
            var f = UnityEngine.Object.Instantiate(_fieldTemplate.gameObject, parent, false).GetComponent<TMP_InputField>();
            f.name = "Value"; Quiet(f.gameObject); f.gameObject.SetActive(true);
            f.onValueChanged = new TMP_InputField.OnChangeEvent(); f.onEndEdit = new TMP_InputField.SubmitEvent();
            f.onSubmit = new TMP_InputField.SubmitEvent(); f.onSelect = new TMP_InputField.SelectionEvent(); f.onDeselect = new TMP_InputField.SelectionEvent();
            f.characterLimit = 9; f.contentType = TMP_InputField.ContentType.Standard; f.lineType = TMP_InputField.LineType.SingleLine;
            if (f.placeholder is TMP_Text ph) ph.text = "";
            if (f.textComponent != null)
            {
                f.textComponent.enableAutoSizing = true; f.textComponent.fontSizeMin = 12f; f.textComponent.fontSizeMax = 22f;
                f.textComponent.alignment = TextAlignmentOptions.Center; f.textComponent.fontStyle = FontStyles.Bold;
            }
            f.onEndEdit.AddListener(text =>
            {
                if (_on && s.Parse(text, out float v)) s.Set(v);
                f.SetTextWithoutNotify(s.Number(s.Get()));   // what the car took (a value can be kept within its limits)
            });
            _fields.Add(f);
            return f;
        }

        private static void Flags(FlagsItem f)
        {
            int per = 3, lines = (f.Labels.Length + per - 1) / per;
            var r = Row(lines * 44f);
            float w = (RowW - (per - 1) * 8f) / per;
            for (int i = 0; i < f.Labels.Length; i++)
            {
                int k = i;
                var b = NewButton(r, f.Labels[i], Grey, 21f, () => { if (_on) f.Set(k, !f.Get(k)); });
                Place((RectTransform)b.transform, (i % per) * (w + 8f), (i / per) * 44f + 3f, w, 38f);
                _updaters.Add(() => { Tab(b, f.Get(k)); b.interactable = _on; });
            }
        }

        private static void Buttons(ButtonsItem bs)
        {
            var r = Row(52f);
            int n = bs.Labels.Length;
            float w = Mathf.Min(200f, (RowW - (n - 1) * 8f) / n);
            for (int i = 0; i < n; i++)
            {
                int k = i;
                var b = NewButton(r, bs.Labels[i], bs.Green ? Green : Grey, 23f, () => { if (_on) bs.Do[k](); });
                Place((RectTransform)b.transform, i * (w + 8f), 6f, w, 44f);
                _updaters.Add(() => Enable(b, _on && (bs.On?.Invoke(k) ?? true)));
            }
        }

        // ------------------------------------------------------------------ pieces

        private static Button NewButton(Transform parent, string label, Color colour, float size, Action onClick)
        {
            var b = UnityEngine.Object.Instantiate(_buttonTemplate, parent, false);
            b.name = "Button " + label; Quiet(b.gameObject);
            b.onClick = new Button.ButtonClickedEvent(); b.onClick.AddListener(() => { try { onClick(); } catch (Exception e) { Plugin.Fault("button " + label, e); } });
            var icon = b.transform.Find("Image"); if (icon != null) icon.gameObject.SetActive(false);
            var t = b.GetComponentInChildren<TextMeshProUGUI>(true);
            if (t != null) { t.text = Esc(label); t.color = colour; t.enableAutoSizing = true; t.fontSizeMax = size; t.fontSizeMin = 12f; t.enableWordWrapping = false; }
            var c = b.colors; c.disabledColor = new Color(.86f, .84f, .78f, 1f); b.colors = c;
            return b;
        }

        /// A one-character label at a fixed size (auto-size shrinks it to a dot inside the button's margins).
        private static void Fixed(Button b, float size)
        {
            var t = b.GetComponentInChildren<TextMeshProUGUI>(true);
            if (t == null) return;
            t.enableAutoSizing = false; t.fontSize = size; t.fontStyle = FontStyles.Bold; t.alignment = TextAlignmentOptions.Center;
            t.margin = Vector4.zero; var r = t.rectTransform; r.anchorMin = Vector2.zero; r.anchorMax = Vector2.one; r.offsetMin = r.offsetMax = Vector2.zero;
        }

        private static void Enable(Button b, bool on)
        {
            if (b.interactable == on) return;
            b.interactable = on;
            var t = b.GetComponentInChildren<TextMeshProUGUI>(true);
            if (t != null) { var c = t.color; c.a = on ? 1f : .45f; t.color = c; }
        }

        /// A button that is on (a tab shown, a role set): the pressed face and green writing, as the game marks a choice.
        private static void Tab(Button b, bool on)
        {
            var img = b.GetComponent<Image>();
            var want = on ? FaceOn : Color.white;
            if (img != null && img.color != want) img.color = want;
            var t = b.GetComponentInChildren<TextMeshProUGUI>(true);
            if (t != null) { var c = on ? Green : Grey; c.a = b.interactable ? 1f : .45f; if (t.color != c) t.color = c; }
        }

        private static TextMeshProUGUI Text(Transform parent, float size, Color colour, TextAlignmentOptions align)
        {
            var go = new GameObject("Text", typeof(RectTransform)); go.transform.SetParent(parent, false);
            var t = go.AddComponent<TextMeshProUGUI>();
            t.font = _style.font; t.fontSharedMaterial = _style.fontSharedMaterial;
            t.fontSize = size; t.color = colour; t.alignment = align; t.raycastTarget = false;
            t.enableWordWrapping = false; t.overflowMode = TextOverflowModes.Ellipsis; t.richText = true;
            return t;
        }

        private static string Esc(string s) => (s ?? "").Replace("<", "‹").Replace(">", "›");

        private static void Place(RectTransform r, float left, float top, float w, float h)
        { r.anchorMin = r.anchorMax = r.pivot = new Vector2(0f, 1f); r.anchoredPosition = new Vector2(left, -top); r.sizeDelta = new Vector2(w, h); }
        private static void Band(RectTransform r, float left, float right, float top, float height)
        {
            r.anchorMin = new Vector2(0f, 1f); r.anchorMax = new Vector2(1f, 1f); r.pivot = new Vector2(0f, 1f);
            r.offsetMin = new Vector2(left, -top - height); r.offsetMax = new Vector2(-right, -top);
        }
        private static void Stretch(RectTransform r, float x, float y) { r.anchorMin = Vector2.zero; r.anchorMax = Vector2.one; r.offsetMin = new Vector2(x, y); r.offsetMax = new Vector2(-x, -y); }
    }

    /// Typing a number in the panel: the game takes no keys meanwhile (its own check for its text fields, as for the chat).
    [HarmonyPatch(typeof(mainscript), nameof(mainscript.SomeInputSelected))]
    internal static class PanelTyping
    {
        private static void Postfix(ref bool __result) { if (!__result && GameUi.Typing) __result = true; }
    }
}
