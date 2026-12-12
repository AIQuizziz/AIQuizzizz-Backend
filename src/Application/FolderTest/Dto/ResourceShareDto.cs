namespace CleanArchitectureBase.Application.FolderTest.Dto;

public class ResourceShareDto
{
    public Guid Id { get; set; }
    public string? VisibilityMode { get; set; }
    public List<SharingModelDto> SharingModel { get; set; } = new();
}

public class SharingModelDto
{
    public string? ShareMode { get; set; }
    public Guid UserId { get; set; }
    public string? FullName { get; set; }

    /// <summary>Thư mục tổ tiên cấp quyền này (null khi cấp trực tiếp ở chính thư mục)</summary>
    public Guid? InheritedFromFolderId { get; set; }

    /// <summary>Tên thư mục ở InheritedFromFolderId (null khi cấp trực tiếp)</summary>
    public string? InheritedFromFolderName { get; set; }
}


public class UpsertSharingModelDto
{
    public string? ShareMode { get; set; }
    public Guid SharingUserId { get; set; }
}
