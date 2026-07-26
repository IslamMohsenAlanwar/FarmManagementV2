namespace FarmManagement.API.DTOs
{
    public class FeedReportDto
    {
        public int ChickAge { get; set; }

        // ===== لكل طائر =====
        public decimal TargetFeedPerBirdGram { get; set; }          // مستهدف لكل طائر (جرام)
        public decimal ActualFeedPerBirdGram { get; set; }          // فعلي لكل طائر (جرام)
        public decimal AchievementPerBirdPercent { get; set; }

        public decimal CumulativeTargetFeedPerBirdKg { get; set; }  // التراكمي المستهدف لكل طائر (كجم)
        public decimal CumulativeActualFeedPerBirdKg { get; set; }  // التراكمي الفعلي لكل طائر (كجم)
        public decimal CumulativeAchievementPerBirdPercent { get; set; }

        // ===== للعنبر =====
        public decimal TargetFeedPerHouseTon { get; set; }          // مستهدف العنبر (طن)
        public decimal ActualFeedPerHouseTon { get; set; }          // فعلي العنبر (طن)
        public decimal AchievementHousePercent { get; set; }

        public decimal CumulativeTargetFeedHouseTon { get; set; }   // التراكمي المستهدف للعنبر (طن)
        public decimal CumulativeActualFeedHouseTon { get; set; }   // التراكمي الفعلي للعنبر (طن)
        public decimal CumulativeAchievementHousePercent { get; set; }
    }
}