namespace DefaultNamespace
{
    public class ConstData
    {
        public const float SCALE = 1000;

        public const int INPUT_HEIGHT = 256;
        public const int INPUT_WIDTH = 256;
        
        public static readonly DHParas[] AuboI3DhParas = new DHParas[] {
            new DHParas(0,160/SCALE,90,0),
            new DHParas(264/SCALE,0,0,90),
            new DHParas(260/SCALE,0,0,0),
            new DHParas(0,102.5f/SCALE,-90,-90),
            new DHParas(0,102.5f/SCALE,90,0),
            new DHParas(0,94/SCALE,0,0)
        };
        
        public static readonly DHParas[] AuboE5DhParas = new DHParas[] {
            new DHParas(0,121/SCALE,90,0),
            new DHParas(408/SCALE,0,0,90),
            new DHParas(376/SCALE,0,0,0),
            new DHParas(0,102.5f/SCALE,-90,-90),
            new DHParas(0,102.5f/SCALE,90,0),
            new DHParas(0,94/SCALE,0,0)
        };

        public static readonly RewardConfig DefaultRewardConfig = new RewardConfig()
        {
            wPos = 1.0f,
            kPos = 4.0f,
            wDelta = 2.0f,
            wJitter = 0.10f,
            stepPenalty = 0.1f,
            successBonus = 20.0f,
            timeoutPenalty = 3.0f,
            collisionPenalty = 5.0f,
            successEps = 0.02f
        };
    }
}