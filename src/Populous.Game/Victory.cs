namespace Populous.Game;

public sealed class Victory(GameData data)
{
    private readonly Sprite portrait = Graphics.Portrait(data.Read("lord.pic"));
    private readonly Sprite[] patches = Graphics.Mouths(data.Read("mouths.pic"), data.Read("lord.pic"));

    // $69440 and $694de: the last world uses a different phrase from the ten rank greetings.
    public static int[] Speech(int world, int nextWorld) => world == 494 ? [0, 1, 3, 5, 6] : (nextWorld / 50) switch
    {
        0 => [0, 9], 1 => [0, 5], 2 => [0, 3], 3 => [0, 7], 4 => [0, 1, 8],
        5 => [0, 2], 6 => [0, 1, 2], 7 => [0, 9, 6], 8 => [0, 1, 6], _ => [0, 3, 6]
    };

    public void Draw(uint[] pixels, int tick, bool eyes)
    {
        portrait.Pixels.CopyTo(pixels, 0);
        void Patch(int frame, int x, int y)
        {
            var sprite = patches[frame];
            for (int row = 0; row < sprite.Height; row++)
                Array.Copy(sprite.Pixels, row * sprite.Width, pixels, (y + row) * 320 + x, sprite.Width);
        }
        Patch(4 - Math.Abs(tick % 8 - 4), 144, 135);
        if (eyes) Patch(5, 128, 75);
    }
}
