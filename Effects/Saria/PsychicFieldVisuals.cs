namespace SariaMod.Items.Strange
{
    public partial class PsychicFieldProjectile
    {
        internal void DrawFieldBody(float minimumLineWidth = 0f)
            => PsychicFieldDrawSystem.DrawPreview(this, minimumLineWidth);
    }
}
