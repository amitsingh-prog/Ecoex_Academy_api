namespace Ecoeex_Academy_Api.DTO
{
    // Everything is nullable so that validation errors use the same { message } format
    // as the rest of the API (see KnowledgeContent).

    public class KnowledgeStat
    {
        public string? Num { get; set; }
        public string? Text { get; set; }
    }

    public class KnowledgePageHeader
    {
        public string? LogoUrl { get; set; }
        public string? Eyebrow { get; set; }
        public string? Title { get; set; }
        public string? Subtitle { get; set; }
        public string? Intro { get; set; }
        public List<KnowledgeStat>? Stats { get; set; }
    }

    public class KnowledgePageFooter
    {
        public string? Eyebrow { get; set; }
        public string? Title { get; set; }
        public string? Text { get; set; }
        public string? Ask { get; set; }
        public string? Button { get; set; }
        public string? Note { get; set; }
    }

    public class KnowledgePage
    {
        public KnowledgePageHeader? Head { get; set; }
        public KnowledgePageFooter? Foot { get; set; }
        // Set for a card that opens an uploaded HTML file instead of sections.
        public string? HtmlUrl { get; set; }
    }

    public class KnowledgeBlockItem
    {
        public string? Title { get; set; }
        public string? Text { get; set; }
        public string? Name { get; set; }
        public string? Points { get; set; }
        public string? Tag { get; set; }
        public string? Kind { get; set; }
        public string? Horizon { get; set; }
        public string? Steps { get; set; }
    }

    // One content block. Only the fields that belong to its Type are used.
    public class KnowledgeBlock
    {
        public string? Type { get; set; }
        public string? Heading { get; set; }
        public string? Html { get; set; }
        public string? Src { get; set; }
        public List<KnowledgeBlockItem>? Items { get; set; }

        // table
        public string? Col1 { get; set; }
        public string? Col2 { get; set; }
        public string? Row1 { get; set; }
        public string? Row2 { get; set; }
        public string? T1 { get; set; }
        public string? X1 { get; set; }
        public string? T2 { get; set; }
        public string? X2 { get; set; }
        public string? T3 { get; set; }
        public string? X3 { get; set; }
        public string? T4 { get; set; }
        public string? X4 { get; set; }

        // two-lens diagram
        public string? ATitle { get; set; }
        public string? AText { get; set; }
        public string? ANote { get; set; }
        public string? FTitle { get; set; }
        public string? FText { get; set; }
        public string? FNote { get; set; }

        // diagram words; empty means the ready-made words
        public string? LeftBox { get; set; }
        public string? Centre { get; set; }
        public string? RightBox { get; set; }
        public string? LeftArrow { get; set; }
        public string? LeftNote { get; set; }
        public string? RightArrow { get; set; }
        public string? RightNote { get; set; }
        public string? BothTitle { get; set; }
        public string? BothText { get; set; }
        public string? ImpactTitle { get; set; }
        public string? ImpactText { get; set; }
        public string? FinancialTitle { get; set; }
        public string? FinancialText { get; set; }
        public string? NoneTitle { get; set; }
        public string? NoneText { get; set; }
    }

    public class KnowledgeCardRequest
    {
        // Empty for a card made from sections; left out to keep what is stored.
        public string? HtmlUrl { get; set; }
        public string? Title { get; set; }
        public string? Slug { get; set; }
        public string? ShortDescription { get; set; }
        public string? ImageUrl { get; set; }
        public string? Status { get; set; }
    }

    public class KnowledgeSectionRequest
    {
        public string? MenuName { get; set; }
        public string? CardText { get; set; }
        public string? Label { get; set; }
        public string? SectionTitle { get; set; }
        public string? Description { get; set; }
        public string? ImageUrl { get; set; }
        public List<KnowledgeBlock>? Blocks { get; set; }
    }

    public class KnowledgeSettingsRequest
    {
        public string? LogoUrl { get; set; }
        public string? HeaderTitle { get; set; }
        public string? HeaderDescription { get; set; }
        public string? HeaderImageUrl { get; set; }
    }

    public class KnowledgeStatusRequest
    {
        public string? Status { get; set; }
    }

    public class KnowledgeMoveRequest
    {
        public int Direction { get; set; }
    }
}
