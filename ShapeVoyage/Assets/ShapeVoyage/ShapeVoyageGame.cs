using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace ShapeVoyage
{
    public enum PuzzleState
    {
        Title,
        Playing,
        Paused,
        Settings,
        Won,
        Lost
    }

    public sealed class ShapeVoyageGame : MonoBehaviour
    {
        const int GridSize = 4;
        const int MistakeLimit = 5;
        const float BoardStep = 82f;
        const float PieceStep = 76f;
        const int SampleRate = 22050;

        static readonly Vector2Int[] KiteCells =
        {
            new Vector2Int(1, 0), new Vector2Int(2, 0),
            new Vector2Int(0, 1), new Vector2Int(1, 1), new Vector2Int(2, 1), new Vector2Int(3, 1),
            new Vector2Int(0, 2), new Vector2Int(1, 2), new Vector2Int(2, 2), new Vector2Int(3, 2),
            new Vector2Int(1, 3), new Vector2Int(2, 3)
        };

        static readonly PieceDefinition[] PieceDefinitions =
        {
            new PieceDefinition("Sky", new[] { new Vector2Int(0, 0), new Vector2Int(1, 0), new Vector2Int(0, 1) }, Palette.DeepTeal),
            new PieceDefinition("Coral", new[] { new Vector2Int(0, 0), new Vector2Int(0, 1), new Vector2Int(1, 1) }, Palette.WarmCoral),
            new PieceDefinition("Sun", new[] { new Vector2Int(1, 0), new Vector2Int(0, 1), new Vector2Int(1, 1) }, Palette.Marigold),
            new PieceDefinition("Berry", new[] { new Vector2Int(0, 0), new Vector2Int(1, 0), new Vector2Int(1, 1) }, Palette.BerryAccent)
        };

        readonly HashSet<Vector2Int> _targetCells = new HashSet<Vector2Int>(KiteCells);
        readonly HashSet<Vector2Int> _occupiedCells = new HashSet<Vector2Int>();
        readonly Dictionary<Vector2Int, Image> _boardCellImages = new Dictionary<Vector2Int, Image>();
        readonly List<PuzzlePieceView> _pieces = new List<PuzzlePieceView>();
        readonly Image[] _confetti = new Image[28];
        readonly Vector2[] _confettiVelocity = new Vector2[28];
        readonly float[] _confettiSpin = new float[28];

        RectTransform _canvas;
        RectTransform _board;
        RectTransform _boardFrame;
        RectTransform _titleCard;
        RectTransform _pauseCard;
        RectTransform _outcomeCard;
        TextMeshProUGUI _progressText;
        TextMeshProUGUI _mistakesText;
        TextMeshProUGUI _messageText;
        TextMeshProUGUI _outcomeTitle;
        TextMeshProUGUI _outcomeSubtitle;
        Button _rotateButton;
        Slider _musicSlider;
        Slider _sfxSlider;
        GameObject _hud;
        GameObject _titlePanel;
        GameObject _pausePanel;
        GameObject _settingsPanel;
        GameObject _outcomePanel;
        Image _flash;
        PuzzlePieceView _selectedPiece;
        AudioSource _musicSource;
        AudioSource _sfxSource;
        AudioClip _ambientClip;
        AudioClip _clickClip;
        AudioClip _placeClip;
        AudioClip _missClip;
        AudioClip _winClip;
        PuzzleState _settingsReturnState;
        PuzzleState _state;
        int _mistakes;
        int _placedCount;
        float _musicGain;
        float _sfxGain;
        Coroutine _messageRoutine;
        Coroutine _confettiRoutine;

        public PuzzleState State => _state;
        public int Mistakes => _mistakes;
        public int PlacedCount => _placedCount;
        public int MistakeLimitValue => MistakeLimit;

        void Awake()
        {
            _canvas = GetComponent<RectTransform>();
            if (_canvas == null)
                throw new InvalidOperationException("ShapeVoyageGame must be attached to the GameCanvas.");
            if (TMP_Settings.defaultFontAsset == null)
                throw new InvalidOperationException("TMP Essential Resources have not been imported.");

            _musicGain = PlayerPrefs.GetFloat("ShapeVoyage.MusicGain", 0.45f);
            _sfxGain = PlayerPrefs.GetFloat("ShapeVoyage.SfxGain", 0.65f);

            BuildAudio();
            BuildBoard();
            BuildPieces();
            BuildHud();
            BuildShell();
            BuildConfetti();
            ResetPuzzle();
            SetState(PuzzleState.Title);
            _musicSource.Play();
        }

        void OnDestroy()
        {
            Time.timeScale = 1f;
            if (_ambientClip != null) Destroy(_ambientClip);
            if (_clickClip != null) Destroy(_clickClip);
            if (_placeClip != null) Destroy(_placeClip);
            if (_missClip != null) Destroy(_missClip);
            if (_winClip != null) Destroy(_winClip);
        }

        public void StartRun()
        {
            if (_state == PuzzleState.Title)
                SetState(PuzzleState.Playing);
        }

        public void ResetRun()
        {
            ResetPuzzle();
            SetState(PuzzleState.Title);
        }

        public bool TryPlacePiece(int pieceIndex, int originX, int originY)
        {
            if (_state != PuzzleState.Playing || pieceIndex < 0 || pieceIndex >= _pieces.Count)
                return false;

            var piece = _pieces[pieceIndex];
            if (piece.IsPlaced)
                return false;

            var cells = piece.Cells;
            var canPlace = true;
            foreach (var cell in cells)
            {
                var boardCell = new Vector2Int(originX + cell.x, originY + cell.y);
                if (!_targetCells.Contains(boardCell) || _occupiedCells.Contains(boardCell))
                {
                    canPlace = false;
                    break;
                }
            }

            if (!canPlace)
            {
                RegisterMistake(piece);
                return false;
            }

            foreach (var cell in cells)
            {
                var boardCell = new Vector2Int(originX + cell.x, originY + cell.y);
                _occupiedCells.Add(boardCell);
                _boardCellImages[boardCell].color = piece.PieceColor;
            }

            piece.PlaceOnBoard(_board, originX, originY, BoardStep);
            _placedCount++;
            _selectedPiece = null;
            _rotateButton.interactable = false;
            UpdateHud();
            Play(_placeClip, 0.9f + UnityEngine.Random.Range(-0.08f, 0.08f));
            StartCoroutine(Pop(piece.transform));
            ShowMessage("Lovely fit!", Palette.DeepTeal);

            if (_placedCount == PieceDefinitions.Length)
            {
                SetState(PuzzleState.Won);
                Play(_winClip, 1f);
                BurstConfetti();
            }

            return true;
        }

        public void SelectPiece(PuzzlePieceView piece)
        {
            if (_state != PuzzleState.Playing || piece == null || piece.IsPlaced)
                return;
            if (_selectedPiece != null)
                _selectedPiece.SetSelected(false);
            _selectedPiece = piece;
            _selectedPiece.SetSelected(true);
            _rotateButton.interactable = true;
            ShowMessage($"{piece.PieceName} piece selected", Palette.DeepTeal);
        }

        public void RotateSelectedPiece()
        {
            if (_state != PuzzleState.Playing || _selectedPiece == null)
                return;
            _selectedPiece.RotateClockwise();
            Play(_placeClip, 1.08f);
        }

        internal void TryPlaceDraggedPiece(PuzzlePieceView piece, PointerEventData eventData)
        {
            if (_state != PuzzleState.Playing || piece == null || piece.IsPlaced)
            {
                piece?.ReturnToTray();
                return;
            }

            if (!RectTransformUtility.RectangleContainsScreenPoint(_board, eventData.position, null))
            {
                piece.ReturnToTray();
                return;
            }

            var centerWorld = _canvas.TransformPoint(piece.RectTransform.anchoredPosition);
            var boardCenter = _board.InverseTransformPoint(centerWorld);
            var bounds = piece.GetBounds();
            var originX = Mathf.RoundToInt(
                (boardCenter.x + _board.rect.width * 0.5f - bounds.x * BoardStep * 0.5f) / BoardStep);
            var originY = Mathf.RoundToInt(
                (_board.rect.height * 0.5f - boardCenter.y - bounds.y * BoardStep * 0.5f) / BoardStep);
            TryPlacePiece(piece.PieceIndex, originX, originY);
        }

        void BuildBoard()
        {
            _boardFrame = CreateImage(_canvas, "KiteBoardFrame", Palette.CanvasPaper,
                new Vector2(GridSize * BoardStep + 42f, GridSize * BoardStep + 42f), new Vector2(210f, -24f), false);
            AddShadow(_boardFrame.GetComponent<Image>());
            var frameOutline = _boardFrame.gameObject.AddComponent<Outline>();
            frameOutline.effectColor = WithAlpha(Palette.DeepTeal, 0.24f);
            frameOutline.effectDistance = new Vector2(2f, -2f);
            AddText(_canvas, "BoardLabel", "KITE SILHOUETTE", new Vector2(360f, 42f),
                new Vector2(210f, 205f), 21f, Palette.DeepTeal, TextAlignmentOptions.Center);

            _board = CreateRect(_boardFrame, "KiteGrid", new Vector2(GridSize * BoardStep, GridSize * BoardStep), Vector2.zero);
            foreach (var cell in KiteCells)
            {
                var position = new Vector2(
                    -_board.rect.width * 0.5f + (cell.x + 0.5f) * BoardStep,
                    _board.rect.height * 0.5f - (cell.y + 0.5f) * BoardStep);
                var image = CreateImage(_board, $"TargetCell_{cell.x}_{cell.y}", Palette.BoardSage,
                    new Vector2(BoardStep - 9f, BoardStep - 9f), position, false).GetComponent<Image>();
                image.raycastTarget = false;
                _boardCellImages.Add(cell, image);
            }
        }

        void BuildPieces()
        {
            var slotPositions = new[]
            {
                new Vector2(-660f, 112f), new Vector2(-390f, 112f),
                new Vector2(-660f, -145f), new Vector2(-390f, -145f)
            };

            for (var i = 0; i < PieceDefinitions.Length; i++)
            {
                var definition = PieceDefinitions[i];
                var slot = CreateImage(_canvas, $"PieceSlot_{i + 1}", WithAlpha(Palette.BoardSage, 0.5f),
                    new Vector2(240f, 214f), slotPositions[i], false);
                AddShadow(slot.GetComponent<Image>());
                AddText(slot, "PieceLabel", definition.Name, new Vector2(210f, 44f),
                    new Vector2(0f, 76f), 24f, Palette.Ink, TextAlignmentOptions.Center);
                var pieceObject = new GameObject($"Piece_{i + 1}_{definition.Name}", typeof(RectTransform));
                var pieceRect = pieceObject.GetComponent<RectTransform>();
                pieceRect.SetParent(_canvas, false);
                pieceRect.anchorMin = pieceRect.anchorMax = new Vector2(0.5f, 0.5f);
                pieceRect.pivot = new Vector2(0.5f, 0.5f);
                pieceRect.sizeDelta = new Vector2(2f * PieceStep, 2f * PieceStep);
                pieceRect.anchoredPosition = slotPositions[i] + new Vector2(0f, -20f);
                var view = pieceObject.AddComponent<PuzzlePieceView>();
                view.Initialize(this, i, definition.Name, definition.Cells, definition.Color, _canvas,
                    slotPositions[i] + new Vector2(0f, -20f), PieceStep);
                _pieces.Add(view);
            }
        }

        void BuildHud()
        {
            _hud = new GameObject("GameHUD", typeof(RectTransform));
            _hud.transform.SetParent(_canvas, false);
            var hudRect = _hud.GetComponent<RectTransform>();
            Stretch(hudRect);

            AddText(hudRect, "GameTitle", "SHAPE VOYAGE", new Vector2(400f, 68f),
                new Vector2(-650f, 466f), 38f, Palette.DeepTeal, TextAlignmentOptions.Left);
            AddText(hudRect, "GoalText", "Build the kite", new Vector2(420f, 54f),
                new Vector2(80f, 465f), 30f, Palette.Ink, TextAlignmentOptions.Center);
            _progressText = AddText(hudRect, "ProgressText", "Pieces 0 / 4", new Vector2(230f, 42f),
                new Vector2(535f, 466f), 24f, Palette.DeepTeal, TextAlignmentOptions.Center);
            _mistakesText = AddText(hudRect, "MistakesText", "Tries 0 / 5", new Vector2(220f, 38f),
                new Vector2(535f, 426f), 21f, Palette.Ink, TextAlignmentOptions.Center);
            _messageText = AddText(hudRect, "MessageText", "Tap a piece, turn it, then drag it into the kite.",
                new Vector2(950f, 46f), new Vector2(0f, -410f), 22f, Palette.Ink, TextAlignmentOptions.Center);

            _rotateButton = CreateButton(hudRect, "RotateButton", "Turn piece",
                new Vector2(260f, 74f), new Vector2(660f, 15f), Palette.Marigold, Palette.Ink,
                RotateSelectedPiece, 26f);
            _rotateButton.interactable = false;

            CreateButton(hudRect, "PauseButton", "Pause",
                new Vector2(160f, 60f), new Vector2(780f, 466f), Palette.DeepTeal, Palette.CanvasPaper,
                () => SetState(PuzzleState.Paused), 23f);
        }

        void BuildShell()
        {
            _titlePanel = CreateOverlay("TitlePanel", WithAlpha(Palette.Ink, 0.38f));
            _titleCard = CreateImage(_titlePanel.transform, "TitleCard", Palette.CanvasPaper,
                new Vector2(760f, 520f), Vector2.zero, false);
            AddShadow(_titleCard.GetComponent<Image>());
            AddText(_titleCard, "Title", "Shape Voyage", new Vector2(680f, 110f),
                new Vector2(0f, 130f), 74f, Palette.DeepTeal, TextAlignmentOptions.Center);
            AddText(_titleCard, "Tagline", "A tiny kite. Four paper pieces. One bright idea.",
                new Vector2(660f, 70f), new Vector2(0f, 45f), 27f, Palette.Ink, TextAlignmentOptions.Center);
            AddText(_titleCard, "HowToPlay", "Drag each shape into the kite. Turn a piece if it needs to fit.\nYou have five tries to find the right places.",
                new Vector2(630f, 105f), new Vector2(0f, -45f), 23f, Palette.Ink, TextAlignmentOptions.Center);
            CreateButton(_titleCard, "StartButton", "Start building",
                new Vector2(300f, 76f), new Vector2(0f, -145f), Palette.WarmCoral, Palette.CanvasPaper,
                StartRun, 29f);
            CreateButton(_titleCard, "TitleSettingsButton", "Sound settings",
                new Vector2(250f, 58f), new Vector2(0f, -225f), Palette.BoardSage, Palette.Ink,
                () => OpenSettings(PuzzleState.Title), 22f);

            _pausePanel = CreateOverlay("PausePanel", WithAlpha(Palette.Ink, 0.45f));
            _pauseCard = CreateImage(_pausePanel.transform, "PauseCard", Palette.CanvasPaper,
                new Vector2(650f, 480f), Vector2.zero, false);
            AddShadow(_pauseCard.GetComponent<Image>());
            AddText(_pauseCard, "PauseTitle", "Taking a breather?", new Vector2(580f, 90f),
                new Vector2(0f, 145f), 52f, Palette.DeepTeal, TextAlignmentOptions.Center);
            CreateButton(_pauseCard, "ResumeButton", "Keep building",
                new Vector2(300f, 70f), new Vector2(0f, 55f), Palette.DeepTeal, Palette.CanvasPaper,
                () => SetState(PuzzleState.Playing), 27f);
            CreateButton(_pauseCard, "PauseSettingsButton", "Sound settings",
                new Vector2(260f, 60f), new Vector2(0f, -35f), Palette.BoardSage, Palette.Ink,
                () => OpenSettings(PuzzleState.Paused), 23f);
            CreateButton(_pauseCard, "RestartButton", "Start this puzzle again",
                new Vector2(330f, 62f), new Vector2(0f, -120f), Palette.WarmCoral, Palette.CanvasPaper,
                RestartRun, 23f);
            CreateButton(_pauseCard, "PauseTitleButton", "Back to title",
                new Vector2(240f, 54f), new Vector2(0f, -205f), Palette.CanvasPaper, Palette.Ink,
                BackToTitle, 21f);

            _settingsPanel = CreateOverlay("SettingsPanel", WithAlpha(Palette.Ink, 0.48f));
            var settingsCard = CreateImage(_settingsPanel.transform, "SettingsCard", Palette.CanvasPaper,
                new Vector2(720f, 540f), Vector2.zero, false);
            AddShadow(settingsCard.GetComponent<Image>());
            AddText(settingsCard, "SettingsTitle", "Sound settings", new Vector2(650f, 86f),
                new Vector2(0f, 190f), 54f, Palette.DeepTeal, TextAlignmentOptions.Center);
            AddText(settingsCard, "MusicLabel", "Gentle background sound", new Vector2(560f, 46f),
                new Vector2(0f, 102f), 25f, Palette.Ink, TextAlignmentOptions.Center);
            _musicSlider = CreateSlider(settingsCard, "MusicSlider", new Vector2(500f, 44f),
                new Vector2(0f, 55f), _musicGain, SetMusicGain);
            AddText(settingsCard, "SfxLabel", "Buttons and puzzle sounds", new Vector2(560f, 46f),
                new Vector2(0f, -15f), 25f, Palette.Ink, TextAlignmentOptions.Center);
            _sfxSlider = CreateSlider(settingsCard, "SfxSlider", new Vector2(500f, 44f),
                new Vector2(0f, -62f), _sfxGain, SetSfxGain);
            CreateButton(settingsCard, "SettingsDoneButton", "Done",
                new Vector2(230f, 66f), new Vector2(0f, -190f), Palette.DeepTeal, Palette.CanvasPaper,
                CloseSettings, 26f);

            _outcomePanel = CreateOverlay("OutcomePanel", WithAlpha(Palette.Ink, 0.48f));
            _outcomeCard = CreateImage(_outcomePanel.transform, "OutcomeCard", Palette.CanvasPaper,
                new Vector2(700f, 480f), Vector2.zero, false);
            AddShadow(_outcomeCard.GetComponent<Image>());
            _outcomeTitle = AddText(_outcomeCard, "OutcomeTitle", "Kite complete!", new Vector2(630f, 94f),
                new Vector2(0f, 140f), 58f, Palette.DeepTeal, TextAlignmentOptions.Center);
            _outcomeSubtitle = AddText(_outcomeCard, "OutcomeSubtitle", "Every piece found its place.",
                new Vector2(600f, 60f), new Vector2(0f, 65f), 26f, Palette.Ink, TextAlignmentOptions.Center);
            CreateButton(_outcomeCard, "PlayAgainButton", "Play again",
                new Vector2(280f, 72f), new Vector2(0f, -50f), Palette.WarmCoral, Palette.CanvasPaper,
                RestartRun, 27f);
            CreateButton(_outcomeCard, "OutcomeTitleButton", "Back to title",
                new Vector2(250f, 58f), new Vector2(0f, -145f), Palette.BoardSage, Palette.Ink,
                BackToTitle, 23f);

            _flash = CreateImage(_canvas, "WinFlash", WithAlpha(Palette.Marigold, 0f),
                Vector2.zero, Vector2.zero, false).GetComponent<Image>();
            Stretch(_flash.rectTransform);
            _flash.raycastTarget = false;
            _flash.gameObject.SetActive(false);

            _titlePanel.SetActive(true);
            _pausePanel.SetActive(false);
            _settingsPanel.SetActive(false);
            _outcomePanel.SetActive(false);
        }

        void BuildConfetti()
        {
            var colors = new[] { Palette.DeepTeal, Palette.WarmCoral, Palette.Marigold, Palette.BerryAccent };
            for (var i = 0; i < _confetti.Length; i++)
            {
                var rect = CreateImage(_canvas, $"Confetti_{i + 1}", colors[i % colors.Length],
                    new Vector2(14f, 24f), Vector2.zero, false);
                rect.GetComponent<Image>().raycastTarget = false;
                rect.gameObject.SetActive(false);
                _confetti[i] = rect.GetComponent<Image>();
            }
        }

        void BuildAudio()
        {
            _musicSource = gameObject.AddComponent<AudioSource>();
            _musicSource.playOnAwake = false;
            _musicSource.loop = true;
            _musicSource.spatialBlend = 0f;
            _ambientClip = CreateAmbientClip();
            _musicSource.clip = _ambientClip;

            _sfxSource = gameObject.AddComponent<AudioSource>();
            _sfxSource.playOnAwake = false;
            _sfxSource.loop = false;
            _sfxSource.spatialBlend = 0f;
            _clickClip = CreateNoiseClip("Soft UI click", 0.02f, 0.08f);
            _placeClip = CreateToneClip("Paper place", 880f, 1320f, 0.09f, 0.18f);
            _missClip = CreateToneClip("Soft miss", 250f, 165f, 0.12f, 0.14f);
            _winClip = CreateStingClip();
            ApplyAudioGains();
        }

        void BuildSettingsSliderVisuals(Slider slider)
        {
            slider.navigation = new Navigation { mode = Navigation.Mode.Automatic };
        }

        GameObject CreateOverlay(string name, Color color)
        {
            var overlay = CreateImage(_canvas, name, color, Vector2.zero, Vector2.zero, true);
            Stretch(overlay);
            var image = overlay.GetComponent<Image>();
            image.raycastTarget = true;
            return overlay.gameObject;
        }

        Slider CreateSlider(Transform parent, string name, Vector2 size, Vector2 position, float value, Action<float> changed)
        {
            var root = CreateRect(parent, name, size, position);
            var rootImage = root.gameObject.AddComponent<Image>();
            rootImage.color = WithAlpha(Palette.CanvasPaper, 0f);
            rootImage.raycastTarget = true;
            var background = CreateImage(root, "Track", WithAlpha(Palette.DeepTeal, 0.28f),
                new Vector2(size.x - 42f, 12f), Vector2.zero, false);
            var fill = CreateImage(root, "Fill", Palette.DeepTeal,
                new Vector2(size.x - 42f, 12f), Vector2.zero, false);
            var handle = CreateImage(root, "Handle", Palette.WarmCoral,
                new Vector2(34f, 34f), Vector2.zero, true);
            background.anchorMin = new Vector2(0f, 0.5f);
            background.anchorMax = new Vector2(1f, 0.5f);
            background.offsetMin = new Vector2(21f, -6f);
            background.offsetMax = new Vector2(-21f, 6f);
            fill.anchorMin = new Vector2(0f, 0.5f);
            fill.anchorMax = new Vector2(1f, 0.5f);
            fill.offsetMin = new Vector2(21f, -6f);
            fill.offsetMax = new Vector2(-21f, 6f);
            handle.anchorMin = handle.anchorMax = new Vector2(0.5f, 0.5f);

            var slider = root.gameObject.AddComponent<Slider>();
            slider.minValue = 0f;
            slider.maxValue = 1f;
            slider.direction = Slider.Direction.LeftToRight;
            slider.fillRect = fill;
            slider.handleRect = handle;
            slider.targetGraphic = handle.GetComponent<Image>();
            slider.value = Mathf.Clamp01(value);
            slider.onValueChanged.AddListener(v =>
            {
                PlayUiClick();
                changed(v);
            });
            BuildSettingsSliderVisuals(slider);
            return slider;
        }

        Button CreateButton(Transform parent, string name, string label, Vector2 size, Vector2 position,
            Color background, Color foreground, Action action, float fontSize)
        {
            var rect = CreateImage(parent, name, background, size, position, true);
            var image = rect.GetComponent<Image>();
            image.raycastTarget = true;
            var button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            button.transition = Selectable.Transition.ColorTint;
            button.colors = new ColorBlock
            {
                normalColor = background,
                highlightedColor = Palette.BoardSage,
                pressedColor = Palette.WarmCoral,
                selectedColor = Palette.Marigold,
                disabledColor = WithAlpha(Palette.Ink, 0.35f),
                colorMultiplier = 1f,
                fadeDuration = 0.08f
            };
            AddText(rect, "Label", label, size - new Vector2(16f, 10f), Vector2.zero,
                fontSize, foreground, TextAlignmentOptions.Center);
            button.onClick.AddListener(() =>
            {
                PlayUiClick();
                action();
            });
            return button;
        }

        TextMeshProUGUI AddText(Transform parent, string name, string value, Vector2 size, Vector2 position,
            float fontSize, Color color, TextAlignmentOptions alignment)
        {
            var rect = CreateRect(parent, name, size, position);
            var text = rect.gameObject.AddComponent<TextMeshProUGUI>();
            text.font = TMP_Settings.defaultFontAsset;
            text.text = value;
            text.fontSize = fontSize;
            text.fontSizeMin = fontSize * 0.72f;
            text.fontSizeMax = fontSize;
            text.enableAutoSizing = true;
            text.fontStyle = FontStyles.Bold;
            text.color = color;
            text.alignment = alignment;
            text.textWrappingMode = TextWrappingModes.Normal;
            text.raycastTarget = false;
            var shadow = rect.gameObject.AddComponent<Shadow>();
            shadow.effectColor = WithAlpha(Palette.Ink, 0.14f);
            shadow.effectDistance = new Vector2(1f, -2f);
            return text;
        }

        RectTransform CreateRect(Transform parent, string name, Vector2 size, Vector2 position)
        {
            var gameObject = new GameObject(name, typeof(RectTransform));
            var rect = gameObject.GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = size;
            rect.anchoredPosition = position;
            return rect;
        }

        RectTransform CreateImage(Transform parent, string name, Color color, Vector2 size, Vector2 position, bool raycast)
        {
            var rect = CreateRect(parent, name, size, position);
            var image = rect.gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = raycast;
            return rect;
        }

        void AddShadow(Image image)
        {
            var shadow = image.gameObject.AddComponent<Shadow>();
            shadow.effectColor = WithAlpha(Palette.Ink, 0.18f);
            shadow.effectDistance = new Vector2(0f, -7f);
        }

        void ResetPuzzle()
        {
            _occupiedCells.Clear();
            _mistakes = 0;
            _placedCount = 0;
            foreach (var image in _boardCellImages.Values)
                image.color = Palette.BoardSage;
            foreach (var piece in _pieces)
                piece.ResetForNewRun();
            _selectedPiece = null;
            _rotateButton.interactable = false;
            UpdateHud();
            if (_messageRoutine != null)
            {
                StopCoroutine(_messageRoutine);
                _messageRoutine = null;
            }
            if (_messageText != null)
            {
                _messageText.text = "Tap a piece, turn it, then drag it into the kite.";
                _messageText.color = Palette.Ink;
            }
            foreach (var image in _confetti)
                if (image != null)
                    image.gameObject.SetActive(false);
        }

        void RestartRun()
        {
            ResetPuzzle();
            SetState(PuzzleState.Playing);
        }

        void BackToTitle()
        {
            ResetPuzzle();
            SetState(PuzzleState.Title);
        }

        void OpenSettings(PuzzleState returnState)
        {
            _settingsReturnState = returnState;
            _musicSlider.SetValueWithoutNotify(_musicGain);
            _sfxSlider.SetValueWithoutNotify(_sfxGain);
            SetState(PuzzleState.Settings);
        }

        void CloseSettings()
        {
            SetState(_settingsReturnState);
        }

        void SetState(PuzzleState state)
        {
            _state = state;
            _titlePanel.SetActive(state == PuzzleState.Title);
            _pausePanel.SetActive(state == PuzzleState.Paused);
            _settingsPanel.SetActive(state == PuzzleState.Settings);
            _outcomePanel.SetActive(state == PuzzleState.Won || state == PuzzleState.Lost);
            _hud.SetActive(state == PuzzleState.Playing);
            Time.timeScale = state == PuzzleState.Paused ||
                (state == PuzzleState.Settings && _settingsReturnState == PuzzleState.Paused) ? 0f : 1f;

            if (state == PuzzleState.Won)
            {
                _outcomeTitle.text = "Kite complete!";
                _outcomeSubtitle.text = "Every piece found its place.";
                _outcomeCard.localScale = Vector3.one * 0.84f;
                StartCoroutine(ScaleIn(_outcomeCard));
            }
            else if (state == PuzzleState.Lost)
            {
                _outcomeTitle.text = "A fresh try?";
                _outcomeSubtitle.text = "Every puzzle gets easier with practice.";
                _outcomeCard.localScale = Vector3.one * 0.84f;
                StartCoroutine(ScaleIn(_outcomeCard));
            }
            else if (state == PuzzleState.Paused)
            {
                _pauseCard.localScale = Vector3.one * 0.88f;
                StartCoroutine(ScaleIn(_pauseCard));
            }
            else if (state == PuzzleState.Title)
            {
                _titleCard.localScale = Vector3.one * 0.9f;
                StartCoroutine(ScaleIn(_titleCard));
            }
        }

        void RegisterMistake(PuzzlePieceView piece)
        {
            _mistakes++;
            piece.ReturnToTray();
            _selectedPiece = null;
            _rotateButton.interactable = false;
            UpdateHud();
            Play(_missClip, UnityEngine.Random.Range(0.94f, 1.06f));
            if (_mistakes >= MistakeLimit)
            {
                SetState(PuzzleState.Lost);
                return;
            }
            ShowMessage($"That spot doesn't fit. Try again ({MistakeLimit - _mistakes} tries left).", Palette.WarmCoral);
        }

        void UpdateHud()
        {
            if (_progressText != null)
                _progressText.text = $"Pieces {_placedCount} / {PieceDefinitions.Length}";
            if (_mistakesText != null)
                _mistakesText.text = $"Tries {_mistakes} / {MistakeLimit}";
        }

        void ShowMessage(string message, Color color)
        {
            if (_messageText == null)
                return;
            _messageText.text = message;
            _messageText.color = color;
            if (_messageRoutine != null)
                StopCoroutine(_messageRoutine);
            _messageRoutine = StartCoroutine(ClearMessage());
        }

        IEnumerator ClearMessage()
        {
            yield return new WaitForSecondsRealtime(1.6f);
            if (_state == PuzzleState.Playing && _messageText != null)
            {
                _messageText.text = "Tap a piece, turn it, then drag it into the kite.";
                _messageText.color = Palette.Ink;
            }
        }

        IEnumerator Pop(Transform target)
        {
            var start = target.localScale;
            var peak = start * 1.12f;
            var duration = 0.16f;
            for (var elapsed = 0f; elapsed < duration; elapsed += Time.unscaledDeltaTime)
            {
                var t = elapsed / duration;
                target.localScale = t < 0.5f
                    ? Vector3.Lerp(start, peak, t * 2f)
                    : Vector3.Lerp(peak, start, (t - 0.5f) * 2f);
                yield return null;
            }
            target.localScale = start;
        }

        IEnumerator ScaleIn(RectTransform target)
        {
            var duration = 0.28f;
            for (var elapsed = 0f; elapsed < duration; elapsed += Time.unscaledDeltaTime)
            {
                var t = Mathf.Clamp01(elapsed / duration);
                var eased = 1f + 0.12f * Mathf.Pow(1f - t, 2f) * Mathf.Sin(t * Mathf.PI);
                target.localScale = Vector3.one * (0.84f + 0.16f * t) * eased;
                yield return null;
            }
            target.localScale = Vector3.one;
        }

        void BurstConfetti()
        {
            var palette = new[] { Palette.DeepTeal, Palette.WarmCoral, Palette.Marigold, Palette.BerryAccent };
            for (var i = 0; i < _confetti.Length; i++)
            {
                var image = _confetti[i];
                var rect = image.rectTransform;
                rect.anchoredPosition = _boardFrame.anchoredPosition;
                rect.sizeDelta = new Vector2(UnityEngine.Random.Range(9f, 17f), UnityEngine.Random.Range(14f, 25f));
                rect.localRotation = Quaternion.Euler(0f, 0f, UnityEngine.Random.Range(-30f, 30f));
                image.color = palette[UnityEngine.Random.Range(0, palette.Length)];
                image.gameObject.SetActive(true);
                _confettiVelocity[i] = new Vector2(UnityEngine.Random.Range(-210f, 210f),
                    UnityEngine.Random.Range(180f, 450f));
                _confettiSpin[i] = UnityEngine.Random.Range(-220f, 220f);
            }
            if (_confettiRoutine != null)
                StopCoroutine(_confettiRoutine);
            _confettiRoutine = StartCoroutine(AnimateConfetti());
            StartCoroutine(Flash());
        }

        IEnumerator AnimateConfetti()
        {
            const float duration = 1.25f;
            var elapsed = 0f;
            while (elapsed < duration)
            {
                var delta = Time.unscaledDeltaTime;
                elapsed += delta;
                var fade = 1f - Mathf.Clamp01(elapsed / duration);
                for (var i = 0; i < _confetti.Length; i++)
                {
                    var image = _confetti[i];
                    var rect = image.rectTransform;
                    _confettiVelocity[i] += Vector2.down * (540f * delta);
                    rect.anchoredPosition += _confettiVelocity[i] * delta;
                    rect.Rotate(0f, 0f, _confettiSpin[i] * delta);
                    var color = image.color;
                    color.a = fade;
                    image.color = color;
                }
                yield return null;
            }
            foreach (var image in _confetti)
                image.gameObject.SetActive(false);
        }

        IEnumerator Flash()
        {
            _flash.gameObject.SetActive(true);
            for (var elapsed = 0f; elapsed < 0.12f; elapsed += Time.unscaledDeltaTime)
            {
                _flash.color = WithAlpha(Palette.Marigold, 0.32f * (1f - elapsed / 0.12f));
                yield return null;
            }
            _flash.color = WithAlpha(Palette.Marigold, 0f);
            _flash.gameObject.SetActive(false);
        }

        void SetMusicGain(float value)
        {
            _musicGain = Mathf.Clamp01(value);
            PlayerPrefs.SetFloat("ShapeVoyage.MusicGain", _musicGain);
            ApplyAudioGains();
        }

        void SetSfxGain(float value)
        {
            _sfxGain = Mathf.Clamp01(value);
            PlayerPrefs.SetFloat("ShapeVoyage.SfxGain", _sfxGain);
            ApplyAudioGains();
        }

        void ApplyAudioGains()
        {
            if (_musicSource != null)
                _musicSource.volume = _musicGain * 0.14f;
            if (_sfxSource != null)
                _sfxSource.volume = _sfxGain * 0.72f;
        }

        void PlayUiClick()
        {
            Play(_clickClip, UnityEngine.Random.Range(0.96f, 1.04f));
        }

        void Play(AudioClip clip, float pitch)
        {
            if (_sfxSource == null || clip == null)
                return;
            _sfxSource.pitch = pitch;
            _sfxSource.PlayOneShot(clip);
        }

        AudioClip CreateToneClip(string name, float startHz, float endHz, float duration, float amplitude)
        {
            var count = Mathf.CeilToInt(SampleRate * duration);
            var samples = new float[count];
            for (var i = 0; i < count; i++)
            {
                var t = i / (float)SampleRate;
                var normalized = t / duration;
                var frequency = Mathf.Lerp(startHz, endHz, normalized);
                var edge = Mathf.Min(1f, t / 0.005f, (duration - t) / 0.005f);
                var envelope = Mathf.Clamp01(edge) * Mathf.Exp(-4f * normalized);
                samples[i] = Mathf.Sin(2f * Mathf.PI * frequency * t) * amplitude * envelope;
            }
            var clip = AudioClip.Create(name, count, 1, SampleRate, false);
            clip.SetData(samples, 0);
            return clip;
        }

        AudioClip CreateNoiseClip(string name, float duration, float amplitude)
        {
            var count = Mathf.CeilToInt(SampleRate * duration);
            var samples = new float[count];
            var random = new System.Random(101);
            var filtered = 0f;
            for (var i = 0; i < count; i++)
            {
                var t = i / (float)SampleRate;
                filtered = Mathf.Lerp(filtered, (float)(random.NextDouble() * 2.0 - 1.0), 0.28f);
                var edge = Mathf.Min(1f, t / 0.005f, (duration - t) / 0.005f);
                samples[i] = filtered * amplitude * Mathf.Clamp01(edge);
            }
            var clip = AudioClip.Create(name, count, 1, SampleRate, false);
            clip.SetData(samples, 0);
            return clip;
        }

        AudioClip CreateStingClip()
        {
            const float noteDuration = 0.16f;
            const float gap = 0.11f;
            var count = Mathf.CeilToInt(SampleRate * (noteDuration * 3f + gap * 2f));
            var samples = new float[count];
            var notes = new[] { 523f, 659f, 784f };
            for (var i = 0; i < count; i++)
            {
                var time = i / (float)SampleRate;
                var value = 0f;
                for (var note = 0; note < notes.Length; note++)
                {
                    var local = time - note * gap;
                    if (local < 0f || local > noteDuration)
                        continue;
                    var edge = Mathf.Min(1f, local / 0.005f, (noteDuration - local) / 0.005f);
                    value += Mathf.Sin(2f * Mathf.PI * notes[note] * local) *
                             Mathf.Clamp01(edge) * Mathf.Exp(-3f * local) * 0.17f;
                }
                samples[i] = value;
            }
            var clip = AudioClip.Create("Three-note kite sting", count, 1, SampleRate, false);
            clip.SetData(samples, 0);
            return clip;
        }

        AudioClip CreateAmbientClip()
        {
            const float duration = 5f;
            var count = Mathf.CeilToInt(SampleRate * duration);
            var samples = new float[count];
            var random = new System.Random(304);
            var brown = 0f;
            for (var i = 0; i < count; i++)
            {
                brown = (brown + (float)(random.NextDouble() * 2.0 - 1.0) * 0.018f) / 1.018f;
                var time = i / (float)SampleRate;
                var swell = 0.8f + 0.2f * Mathf.Sin(2f * Mathf.PI * time / duration);
                var edge = Mathf.Min(1f, time / 0.005f, (duration - time) / 0.005f);
                samples[i] = (brown * 0.7f + Mathf.Sin(2f * Mathf.PI * 110f * time) * 0.012f) *
                             swell * Mathf.Clamp01(edge);
            }
            var clip = AudioClip.Create("Soft paper room tone", count, 1, SampleRate, false);
            clip.SetData(samples, 0);
            return clip;
        }

        static Color WithAlpha(Color color, float alpha)
        {
            return new Color(color.r, color.g, color.b, alpha);
        }

        static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }

        sealed class PieceDefinition
        {
            public readonly string Name;
            public readonly Vector2Int[] Cells;
            public readonly Color Color;

            public PieceDefinition(string name, Vector2Int[] cells, Color color)
            {
                Name = name;
                Cells = cells;
                Color = color;
            }
        }

        public sealed class PuzzlePieceView : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler, IPointerClickHandler
        {
            ShapeVoyageGame _owner;
            RectTransform _rect;
            RectTransform _canvas;
            Vector2 _trayPosition;
            Vector2 _dragOffset;
            Vector2Int[] _initialCells;
            Vector2Int[] _cells;
            Color _pieceColor;
            bool _dragging;
            bool _isPlaced;
            float _cellStep;

            public int PieceIndex { get; private set; }
            public string PieceName { get; private set; }
            public bool IsPlaced => _isPlaced;
            public Color PieceColor => _pieceColor;
            public RectTransform RectTransform => _rect;
            public IReadOnlyList<Vector2Int> Cells => _cells;

            public void Initialize(ShapeVoyageGame owner, int index, string pieceName, Vector2Int[] cells,
                Color color, RectTransform canvas, Vector2 trayPosition, float cellStep)
            {
                _owner = owner;
                PieceIndex = index;
                PieceName = pieceName;
                _initialCells = cells.ToArray();
                _cells = _initialCells.ToArray();
                _pieceColor = color;
                _canvas = canvas;
                _rect = GetComponent<RectTransform>();
                _trayPosition = trayPosition;
                _cellStep = cellStep;
                RebuildCells();
            }

            public void OnBeginDrag(PointerEventData eventData)
            {
                if (_isPlaced || _owner.State != PuzzleState.Playing)
                    return;
                _owner.SelectPiece(this);
                if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(_canvas, eventData.position, null, out var pointerLocal))
                    return;
                _dragOffset = _rect.anchoredPosition - pointerLocal;
                _dragging = true;
            }

            public void OnDrag(PointerEventData eventData)
            {
                if (!_dragging || _owner.State != PuzzleState.Playing)
                    return;
                if (RectTransformUtility.ScreenPointToLocalPointInRectangle(_canvas, eventData.position, null, out var pointerLocal))
                    _rect.anchoredPosition = pointerLocal + _dragOffset;
            }

            public void OnEndDrag(PointerEventData eventData)
            {
                if (!_dragging)
                    return;
                _dragging = false;
                _owner.TryPlaceDraggedPiece(this, eventData);
            }

            public void OnPointerClick(PointerEventData eventData)
            {
                if (!_isPlaced)
                    _owner.SelectPiece(this);
            }

            public void RotateClockwise()
            {
                if (_isPlaced)
                    return;
                var height = GetBounds().y;
                _cells = _cells.Select(cell => new Vector2Int((int)height - 1 - cell.y, cell.x))
                    .ToArray();
                NormalizeCells();
                RebuildCells();
            }

            public Vector2Int GetBounds()
            {
                return new Vector2Int(_cells.Max(cell => cell.x) + 1, _cells.Max(cell => cell.y) + 1);
            }

            public void SetSelected(bool selected)
            {
                if (!_isPlaced)
                    _rect.localScale = selected ? Vector3.one * 1.08f : Vector3.one;
            }

            public void PlaceOnBoard(RectTransform board, int originX, int originY, float boardStep)
            {
                var bounds = GetBounds();
                var center = new Vector2(
                    -board.rect.width * 0.5f + originX * boardStep + bounds.x * boardStep * 0.5f,
                    board.rect.height * 0.5f - originY * boardStep - bounds.y * boardStep * 0.5f);
                var canvasPosition = _canvas.InverseTransformPoint(board.TransformPoint(center));
                _rect.anchoredPosition = canvasPosition;
                _isPlaced = true;
                _rect.localScale = Vector3.one;
            }

            public void ReturnToTray()
            {
                _isPlaced = false;
                _dragging = false;
                _rect.anchoredPosition = _trayPosition;
                _rect.localScale = Vector3.one;
                RebuildCells();
            }

            public void ResetForNewRun()
            {
                _cells = _initialCells.ToArray();
                ReturnToTray();
            }

            void NormalizeCells()
            {
                var minX = _cells.Min(cell => cell.x);
                var minY = _cells.Min(cell => cell.y);
                if (minX == 0 && minY == 0)
                    return;
                _cells = _cells.Select(cell => new Vector2Int(cell.x - minX, cell.y - minY)).ToArray();
            }

            void RebuildCells()
            {
                if (_rect == null)
                    return;
                for (var i = _rect.childCount - 1; i >= 0; i--)
                    Destroy(_rect.GetChild(i).gameObject);

                var bounds = GetBounds();
                _rect.sizeDelta = new Vector2(bounds.x * _cellStep, bounds.y * _cellStep);
                for (var i = 0; i < _cells.Length; i++)
                {
                    var cell = _cells[i];
                    var position = new Vector2(
                        (cell.x + 0.5f - bounds.x * 0.5f) * _cellStep,
                        (bounds.y * 0.5f - cell.y - 0.5f) * _cellStep);
                    var block = new GameObject($"Cell_{i + 1}", typeof(RectTransform), typeof(Image));
                    var blockRect = block.GetComponent<RectTransform>();
                    blockRect.SetParent(_rect, false);
                    blockRect.anchorMin = blockRect.anchorMax = new Vector2(0.5f, 0.5f);
                    blockRect.pivot = new Vector2(0.5f, 0.5f);
                    blockRect.sizeDelta = new Vector2(_cellStep - 8f, _cellStep - 8f);
                    blockRect.anchoredPosition = position;
                    var image = block.GetComponent<Image>();
                    image.color = _pieceColor;
                    image.raycastTarget = true;
                    var outline = block.AddComponent<Outline>();
                    outline.effectColor = WithAlpha(Palette.Ink, 0.34f);
                    outline.effectDistance = new Vector2(2f, -2f);
                    var shadow = block.AddComponent<Shadow>();
                    shadow.effectColor = WithAlpha(Palette.Ink, 0.2f);
                    shadow.effectDistance = new Vector2(1f, -3f);
                }
            }
        }
    }
}
