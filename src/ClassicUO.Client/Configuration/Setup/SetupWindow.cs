// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using ClassicUO.Renderer;
using ClassicUO.Utility.Logging;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using SDL3;
using SpriteFont = ClassicUO.Renderer.SpriteFont;

namespace ClassicUO.Configuration.Setup
{
    /// <summary>
    /// Asks for the folder of the game and for the server, before the client itself opens. It draws everything by itself:
    /// the client's own controls need the files it is looking for.
    /// </summary>
    internal class SetupWindow : Microsoft.Xna.Framework.Game
    {
        private const int WIDTH = 580, HEIGHT = 372, LEFT = 24, RIGHT = WIDTH - LEFT, BOX = 28, SIDE = 92, GAP = 10;

        private static readonly Color Back = new Color(30, 31, 36), Field = new Color(18, 19, 22), Line = new Color(74, 77, 88), Lit = new Color(214, 168, 88),
            Plain = new Color(228, 228, 232), Dim = new Color(150, 152, 162), Good = new Color(126, 200, 120), Bad = new Color(236, 118, 104), Key = new Color(52, 54, 63);

        // The one of the world map that reads best: the strokes of Fonts.Regular are too thin and its letters unevenly spaced.
        private static SpriteFont Body => Fonts.Map5;

        private readonly GraphicsDeviceManager _graphics;
        private readonly SetupForm _form;
        private readonly TextField _folder = new TextField(260), _address = new TextField(200), _port = new TextField(5), _version = new TextField(20);

        // Called by the system, from a thread of its own: it may not be collected meanwhile.
        private readonly SDL.SDL_DialogFileCallback _picked;
        private volatile string _pickedFolder;
        private volatile bool _picking, _noPicker;

        private readonly Task<(List<OldClient> Clients, List<string> Games)> _search;
        private bool _searching = true;

        private SpriteBatch _batch;
        private Texture2D _white;
        private float _scale;
        private TextField _typing;
        private KeyboardState _keys;
        private bool _wasDown, _clicked, _released;
        private Vector2 _mouse, _pressedAt;
        private double _blink;
        private Settings _chosen;

        protected SetupWindow(SetupForm form, Func<(List<OldClient>, List<string>)> search)
        {
            _form = form;
            _picked = OnPicked;
            _graphics = new GraphicsDeviceManager(this) { SynchronizeWithVerticalRetrace = true };
            _typing = _folder;

            Window.Title = "RixUO Setup";
            IsMouseVisible = true;
            Resize();

            _folder.Set(form.Folder);
            _address.Set(form.Address);
            _port.Set(form.Port);
            _version.Set(form.Version);

            _search = Task.Run(search);
        }

        /// <returns>The settings to start the client with; null: it was closed</returns>
        public static Settings Show(SetupForm form)
        {
            using SetupWindow window = new SetupWindow(form, Search);
            window.Run();

            return window._chosen;
        }

        protected override void LoadContent()
        {
            base.LoadContent();

            Fonts.Initialize(GraphicsDevice);
            _batch = new SpriteBatch(GraphicsDevice);
            _white = new Texture2D(GraphicsDevice, 1, 1);
            _white.SetData(new[] { Color.White });

            TextInputEXT.TextInput += OnText;
            TextInputEXT.StartTextInput();
        }

        protected override void UnloadContent()
        {
            TextInputEXT.TextInput -= OnText;
            TextInputEXT.StopTextInput();

            base.UnloadContent();
        }

        protected override void Update(GameTime time)
        {
            base.Update(time);
            Resize();

            if (_searching && _search.IsCompleted)
            {
                _searching = false;

                if (_search.IsCompletedSuccessfully)
                {
                    TakeFields();
                    _form.Found(_search.Result.Clients, _search.Result.Games);
                    ShowFields();
                }
                else
                {
                    Log.Warn($"the search for Ultima Online failed: {_search.Exception?.InnerException?.Message}");
                }

                _typing = _form.HasGame ? _address : _folder;
            }

            if (_pickedFolder is { } folder)
            {
                _pickedFolder = null;
                _folder.Set(folder);
            }

            MouseState mouse = Mouse.GetState();
            bool down = mouse.LeftButton == ButtonState.Pressed;

            _mouse = new Vector2(mouse.X, mouse.Y) / _scale;
            _clicked = down && !_wasDown && IsActive;
            _released = !down && _wasDown;
            _wasDown = down;

            if (down && (_clicked || !IsActive))
            {
                _pressedAt = _clicked ? _mouse : new Vector2(-1);
            }

            KeyboardState keys = Keyboard.GetState();

            if (IsActive)
            {
                OnKeys(keys);
            }

            _keys = keys;
            _blink += time.ElapsedGameTime.TotalSeconds;
            TakeFields();
        }

        // Drawing is also where the buttons are pressed: each is laid out in one place only.
        protected override void Draw(GameTime time)
        {
            GraphicsDevice.Clear(Back);
            _batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp, DepthStencilState.None, RasterizerState.CullNone, null, Matrix.CreateScale(_scale));

            int y = 20;

            Text(Fonts.Bold, "Welcome to RixUO", LEFT, y, Plain);
            y += 34;

            Text(Body, "Ultima Online folder", LEFT, y - 2, Dim);
            y += 20;
            TextBox(_folder, LEFT, y, RIGHT - LEFT - SIDE - GAP, "the folder the game is installed in");

            if (Button("Browse...", RIGHT - SIDE, y, SIDE, !_picking))
            {
                Browse();
            }

            y += BOX + 6;
            (string text, Color color) = FolderState();
            Text(Body, text, LEFT, y, color);
            y += 32;

            Text(Body, "Server address", LEFT, y - 2, Dim);
            Text(Body, "Port", RIGHT - SIDE, y - 2, Dim);
            y += 20;
            TextBox(_address, LEFT, y, RIGHT - LEFT - SIDE - GAP, "for example play.yourshard.com");
            TextBox(_port, RIGHT - SIDE, y, SIDE, "2593");
            y += BOX + 16;

            if (_form.NeedsVersion)
            {
                Text(Body, "Client version", LEFT, y + 5, Dim);
                TextBox(_version, LEFT + 110, y, 110, "5.0.8.3");
                Text(Body, "not in the game files, ask your shard", LEFT + 232, y + 5, _form.VersionWillDo ? Dim : Bad);
                y += BOX + 12;
            }

            if (_form.Old != null)
            {
                _form.BringOver = CheckBox("Bring over my options and macros from", _form.Old.Folder, LEFT, y, _form.BringOver);
            }

            if (_form.Problem != null)
            {
                Text(Body, _form.Problem, LEFT, HEIGHT - 72, Bad);
            }

            if (Button("Quit", RIGHT - 2 * SIDE - GAP, HEIGHT - 48, SIDE, true))
            {
                Exit();
            }

            if (Button("Start", RIGHT - SIDE, HEIGHT - 48, SIDE, _form.CanStart, true))
            {
                Start();
            }

            _batch.End();
            _clicked = _released = false;

            base.Draw(time);
            GraphicsCards.Drawn();
        }

        private (string, Color) FolderState()
        {
            if (_form.HasGame)
            {
                return (_form.FoundVersion != null ? $"Game files found, version {_form.FoundVersion}" : "Game files found", Good);
            }

            if (_noPicker)
            {
                return ("This system has no folder window. Please type the path.", Bad);
            }

            if (_folder.Text.Length == 0)
            {
                return (_searching ? "Looking for the game..." : "Not found by itself. Choose the folder with Browse.", Dim);
            }

            return ("No Ultima Online here. It is the folder that has tiledata.mul in it.", Bad);
        }

        private static (List<OldClient>, List<string>) Search()
        {
            List<string> folders = GameFolder.Likely(GameFolder.UsualPlaces()).ToList(), games = GameFolder.Registered();

            games.AddRange(folders);

            return (OldClient.Among(folders, CUOEnviroment.ExecutablePath), games);
        }

        private void Start()
        {
            TakeFields();
            _chosen = _form.Start();
            ShowFields();

            if (_chosen != null)
            {
                Exit();
            }
        }

        private void TakeFields()
        {
            // Setting it looks at the disk.
            if (_form.Folder != _folder.Text)
            {
                _form.Folder = _folder.Text;
            }

            _form.Address = _address.Text;
            _form.Port = _port.Text;
            _form.Version = _version.Text;
        }

        private void ShowFields()
        {
            Show(_folder, _form.Folder);
            Show(_address, _form.Address);
            Show(_port, _form.Port);

            static void Show(TextField field, string text)
            {
                if (field.Text != text)
                {
                    field.Set(text);
                }
            }
        }

        private void Browse()
        {
            string from = _form.HasGame || Directory.Exists(_folder.Text) ? _folder.Text : null;

            _picking = true;
            _noPicker = false;
            SDL.SDL_ShowOpenFolderDialog(_picked, IntPtr.Zero, Window.Handle, from, false);
        }

        private unsafe void OnPicked(IntPtr data, IntPtr folders, int filter)
        {
            // None at all: there is no such window. An empty list: it was closed.
            if (folders == IntPtr.Zero)
            {
                Log.Warn($"no folder window: {SDL.SDL_GetError()}");
                _noPicker = true;
            }
            else if (*(IntPtr*)folders is var folder && folder != IntPtr.Zero)
            {
                _pickedFolder = Marshal.PtrToStringUTF8(folder);
            }

            _picking = false;
        }

        private void OnText(char c)
        {
            _blink = 0;

            switch ((int)c)
            {
                case 2:
                    _typing.MoveTo(0);

                    break;

                case 3:
                    _typing.MoveTo(_typing.Text.Length);

                    break;

                case 8:
                    _typing.Delete(true);

                    break;

                case 127:
                    _typing.Delete(false);

                    break;

                case 9:
                    Next();

                    break;

                case 13:
                    TakeFields();

                    if (_form.CanStart)
                    {
                        Start();
                    }

                    break;

                case 22:
                    _typing.Write(SDL.SDL_GetClipboardText() ?? string.Empty);

                    if (_typing == _address)
                    {
                        TakeFields();
                        _form.SplitAddress();
                        ShowFields();
                    }

                    break;

                default:
                    _typing.Write(c.ToString());

                    break;
            }
        }

        private void OnKeys(KeyboardState keys)
        {
            if (Pressed(Keys.Left))
            {
                _typing.MoveTo(_typing.Marked ? 0 : _typing.Caret - 1);
            }
            else if (Pressed(Keys.Right))
            {
                _typing.MoveTo(_typing.Marked ? _typing.Text.Length : _typing.Caret + 1);
            }
            else if (Pressed(Keys.A) && (keys.IsKeyDown(Keys.LeftControl) || keys.IsKeyDown(Keys.RightControl)))
            {
                _typing.Marked = _typing.Text.Length > 0;
            }

            bool Pressed(Keys key) => keys.IsKeyDown(key) && !_keys.IsKeyDown(key);
        }

        private void Next()
        {
            TextField[] fields = _form.NeedsVersion ? new[] { _folder, _address, _port, _version } : new[] { _folder, _address, _port };

            _typing.Marked = false;
            _typing = fields[(Array.IndexOf(fields, _typing) + 1) % fields.Length];
            _typing.Marked = _typing.Text.Length > 0;
        }

        protected virtual float DisplayScale => SDL.SDL_GetWindowDisplayScale(Window.Handle);

        private void Resize()
        {
            float scale = Math.Max(1f, DisplayScale);

            if (scale == _scale)
            {
                return;
            }

            _scale = scale;
            _graphics.PreferredBackBufferWidth = (int)(WIDTH * scale);
            _graphics.PreferredBackBufferHeight = (int)(HEIGHT * scale);

            if (_batch != null)
            {
                _graphics.ApplyChanges();
            }
        }

        private bool Over(int x, int y, int width, int height) => Inside(_mouse, x, y, width, height);

        private static bool Inside(Vector2 at, int x, int y, int width, int height) => at.X >= x && at.X < x + width && at.Y >= y && at.Y < y + height;

        private void Fill(float x, float y, float width, float height, Color color)
        {
            _batch.Draw(_white, new Vector2(x, y), null, color, 0, Vector2.Zero, new Vector2(width, height), SpriteEffects.None, 0);
        }

        private void Frame(int x, int y, int width, int height, Color line, Color inside)
        {
            Fill(x, y, width, height, line);
            Fill(x + 1, y + 1, width - 2, height - 2, inside);
        }

        private void Text(SpriteFont font, ReadOnlySpan<char> text, float x, float y, Color color) => font.Draw(_batch, text, new Vector2(x, y), color);

        private void TextBox(TextField field, int x, int y, int width, string hint)
        {
            const int INSET = 8;
            bool typing = field == _typing && IsActive;

            if (_clicked && Over(x, y, width, BOX))
            {
                _typing.Marked = false;
                _typing = field;
                _blink = 0;
                field.Click(Body, _mouse.X - x - INSET);
            }

            Frame(x, y, width, BOX, typing ? Lit : Line, Field);

            float middle = y + (BOX - Body.MeasureString("X").Y) / 2;
            ReadOnlySpan<char> shown = field.Shown(Body, width - 2 * INSET);

            if (shown.IsEmpty)
            {
                Text(Body, hint, x + INSET, middle, Line);
            }
            else if (field.Marked && typing)
            {
                Fill(x + INSET - 2, y + 5, Body.MeasureString(shown).X + 4, BOX - 10, new Color(84, 70, 44));
            }

            Text(Body, shown, x + INSET, middle, Plain);

            if (typing && !field.Marked && _blink % 1 < 0.5)
            {
                Fill(x + INSET + field.CaretAt(Body), y + 6, 1, BOX - 12, Plain);
            }
        }

        private bool Button(string text, int x, int y, int width, bool enabled, bool main = false)
        {
            bool over = enabled && Over(x, y, width, BOX);
            Vector2 size = Body.MeasureString(text);

            Frame(x, y, width, BOX, over || main && enabled ? Lit : Line, over ? Line : enabled ? Key : Back);
            Text(Body, text, x + (int)((width - size.X) / 2), y + (BOX - size.Y) / 2, enabled ? Plain : Line);

            return over && _released && Inside(_pressedAt, x, y, width, BOX);
        }

        private bool CheckBox(string text, string below, int x, int y, bool on)
        {
            const int SIZE = 16;
            bool over = Over(x, y, RIGHT - x, 38);

            Frame(x, y + 1, SIZE, SIZE, over ? Lit : Line, Field);

            if (on)
            {
                Fill(x + 4, y + 5, SIZE - 8, SIZE - 8, Lit);
            }

            Text(Body, text, x + SIZE + 8, y - 1, Plain);
            Text(Body, below, x + SIZE + 8, y + 19, Dim);

            return over && _clicked ? !on : on;
        }
    }
}
