namespace SolarVoyage.Core.Flight
{
    /// <summary>한 프레임의 조종 입력 (키 · 버튼에서 만든다).</summary>
    public struct ShipInput
    {
        /// <summary>-1 ~ 1. W/S, A/D.</summary>
        public float Pitch, Yaw;
        /// <summary>Q/E를 누르고 있음.</summary>
        public bool ThrottleUp, ThrottleDown;
        /// <summary>Shift를 누르고 있음 (부스트).</summary>
        public bool Boost;
        /// <summary>X를 이번 프레임에 누름 (빠른 정지).</summary>
        public bool Stop;

        public ShipInput WithoutBoost() { var c = this; c.Boost = false; return c; }

        /// <summary>직접 조종 키를 하나라도 눌렀는지 (자동 이동 · 선회를 푼다).</summary>
        public bool AnyManual => Pitch != 0 || Yaw != 0 || ThrottleUp || ThrottleDown || Boost || Stop;
    }
}
