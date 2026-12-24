using GameShelf.Core.Catalog;

namespace GameShelf.App.Views;

public enum GameAction { EditMetadata, Artwork, MoveLeft, MoveRight, Remove, ToggleFavorite, History, Details, OpenFolder }
public sealed record GameActionRequest(GameEntry Game, GameAction Action);
