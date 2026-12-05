namespace SolarVoyage.Core.Flight
{
    /// <summary>한 프레임의 조종 입력 (키 · 버튼에서 만든다).</summary>
    public struct ShipInput
    {
        /// <summary>-1 ~ 1. W/S, A/D, Z/C.</summary>
        public float Pitch, Yaw, Roll;
        /// <summary>Q/E를 누르고 있음.</summary>
        public bool ThrottleUp, ThrottleDown;
        /// <summary>Shift를 누르고 있음 (부스트).</summary>
        public bool Boost;
        /// <summary>X를 이번 프레임에 누름 (빠른 정지).</summary>
        public bool Stop;
        /// <summary>R을 누르고 있음 (수평 맞추기).</summary>
        public bool Level;

        /// <summary>직접 조종 키를 하나라도 눌렀는지 (자동 이동 · 선회를 푼다).</summary>
        public ShipInput WithoutBoost() { var c = this; c.Boost = false; return c; }

        /// <summary>롤(Z/C)은 방향을 바꾸지 않으므로 자동 이동 · 선회를 풀지 않는다.</summary>
        public ShipInput WithoutRoll() { var c = this; c.Roll = 0; return c; }

        public bool AnyManual => Pitch != 0 || Yaw != 0 || Roll != 0 || ThrottleUp || ThrottleDown || Boost || Stop;
    }
}
